using System;
using System.Collections.Generic;
using System.Threading;
using ColossalFramework;
using UnityEngine;

namespace RealLight.Lighting
{
    /// <summary>
    /// The city as a height field (step 11d) for the shaders: two <see cref="HeightMap"/>s -- one
    /// round the camera's focus at <see cref="NearTexel"/> m, one over the whole map at
    /// <see cref="WholeTexel"/> m -- of the terrain and every building's mesh top, and each one's
    /// sun's shadow height, made on a worker thread and uploaded as half-float textures (globals
    /// _RLCityNear / _RLCityNearSun / _RLCityWhole / _RLCityWholeSun, their places _RLCityNearMap /
    /// _RLCityWholeMap, the sun they are for _RLCitySun, and _RLCity: x 1 once built, y the sky
    /// hidden beyond the screen, z the light shafts' share of the air's light, w the shadows past the
    /// shadow distance -- HeightField.cginc). No extra render: the game's own data.
    /// </summary>
    /// <remarks>
    /// When: the whole map once, then again when the buildings change (a checksum every
    /// <see cref="CheckEvery"/> s); the near one when the focus moves a quarter of its width off its
    /// centre; the shadow heights when the sun moves <see cref="SunStep"/> degrees. One job at a time;
    /// the textures keep the last until the next is done. Buildings are read on the main thread (their
    /// mesh placed as Building.CalculateMeshPosition does); the terrain (TerrainManager.
    /// SampleDetailHeightSmooth: the ground as drawn, buildings' and roads' flattening in) is read by
    /// the worker. Left out: trees, props and elevated roads' decks (a bridge is no roof).
    /// </remarks>
    public sealed class CityHeight
    {
        public const int NearSize = 1024;
        public const double NearTexel = 2.0;
        public const int WholeSize = 2048;

        /// <summary>The game's whole terrain: 9 x 9 tiles of 1920 m (TerrainManager's RAW_RESOLUTION 1080 x RAW_CELL_SIZE 16).</summary>
        public const double WholeWidth = 17280.0;

        public const double WholeTexel = WholeWidth / WholeSize;

        /// <summary>Seconds between the buildings' checksums.</summary>
        public const float CheckEvery = 5f;

        /// <summary>Degrees the sun moves before its shadow heights are swept again (at most every <see cref="SunEvery"/> s).</summary>
        public const double SunStep = 0.1;

        public const float SunEvery = 0.25f;

        /// <summary>
        /// Degrees for the whole map's shadow heights (a third of a second of worker time or more:
        /// its shadows are 2 km and more away, where a quarter of a degree moves a 50 m building's
        /// shadow's tip a few metres by day).
        /// </summary>
        public const double WholeSunStep = 0.25;

        private static readonly int IdNear = Shader.PropertyToID("_RLCityNear");
        private static readonly int IdNearSun = Shader.PropertyToID("_RLCityNearSun");
        private static readonly int IdWhole = Shader.PropertyToID("_RLCityWhole");
        private static readonly int IdWholeSun = Shader.PropertyToID("_RLCityWholeSun");
        private static readonly int IdNearMap = Shader.PropertyToID("_RLCityNearMap");
        private static readonly int IdWholeMap = Shader.PropertyToID("_RLCityWholeMap");
        private static readonly int IdSun = Shader.PropertyToID("_RLCitySun");
        private static readonly int IdCity = Shader.PropertyToID("_RLCity");
        private static readonly int IdShade = Shader.PropertyToID("_RLCityShade");

        private struct Footprint
        {
            public float X, Y, Z, AxX, AxZ, AzX, AzZ, MinX, MinZ, MaxX, MaxZ;
            public float[] Heights;
        }

        // A job for the worker and what it gives back: maps made afresh (null: kept) and the sun swept.
        private sealed class Job
        {
            public List<Footprint> Buildings;
            public bool Whole, Near, SweepWhole;
            public double FocusX, FocusZ;
            public double[] Sun;
            public HeightMap WholeMap, NearMap;
            public byte[] WholeHeight, NearHeight, WholeSun, NearSun;
            public Func<float, float, float> Terrain;
            // The lit floor area by place (CityDome's emitters, the Cinematic look's glow dome): binned from the same buildings
            // on every whole-map job, nothing walked again.
            public double[] LitArea, LitAreaY;
            public float Ms;
            public string Error;
        }

        private Texture2D _near, _nearSun, _whole, _wholeSun;

        // The worker's own buffers, kept from job to job (one job at a time; the textures copy what they get).
        private float[] _wholeRays, _nearRays, _wholeSunHeights, _nearSunHeights;
        private byte[] _wholeHalves, _nearHalves, _wholeSunHalves, _nearSunHalves;
        private HeightMap _nearMap, _wholeMap;
        private volatile Job _done;
        private volatile bool _busy;
        private bool _published;
        private uint _checksum;
        private int _buildingCount;
        private bool _buildingsChanged = true;
        private float _nextCheck;
        private float _nextSun;
        private double[] _sweptSun, _wholeSweptSun;
        private bool _loggedFirst;

        /// <summary>
        /// The lit floor area (m2) per cell of CityDome's grid over the map, and the area x its base's height (m3): from the
        /// last whole-map job (null before one); <see cref="EmitterVersion"/> counts them.
        /// </summary>
        public double[] EmitterArea { get; private set; }
        public double[] EmitterAreaY { get; private set; }
        public int EmitterVersion { get; private set; }

        private CityHeight()
        {
        }

        /// <summary>Null where the GPU can't filter half floats (logged): the features that read it stand aside.</summary>
        public static CityHeight Create()
        {
            if (!SystemInfo.SupportsTextureFormat(TextureFormat.RHalf))
            {
                Log.Msg("city: no half-float textures on this GPU -- the city as a height field is off");
                return null;
            }

            return new CityHeight();
        }

        /// <summary>Built and uploaded at least once (the shaders' _RLCity.x).</summary>
        public bool Ready
        {
            get { return _wholeMap != null && _wholeSun != null; }
        }

        /// <summary>
        /// Every frame while wanted: takes up a finished job, starts the next one due, sets the
        /// globals. <paramref name="sky"/>, <paramref name="shafts"/> (the sun's share of the air's
        /// light, 0 off) and <paramref name="shadows"/>: what the shaders do with it; <paramref name="strength"/>
        /// the sun's shadow strength (the city's shadow lets 1 - it through, as the map's).
        /// </summary>
        public void Tick(Vector3 sunDir, bool sunUp, bool sky, double shafts, bool shadows, float strength)
        {
            Tick(sunDir, sunUp, sky, shafts, shadows, strength, true);
        }

        /// <summary>... <paramref name="publish"/> false: kept up to date (the glow dome's emitters) without the shaders reading it.</summary>
        public void Tick(Vector3 sunDir, bool sunUp, bool sky, double shafts, bool shadows, float strength, bool publish)
        {
            Job done = _done;
            if (done != null)
            {
                _done = null;
                TakeUp(done);
            }

            float now = Time.realtimeSinceStartup;
            if (now >= _nextCheck)
            {
                _nextCheck = now + CheckEvery;
                uint sum;
                int count;
                Checksum(out sum, out count);
                if (sum != _checksum || count != _buildingCount)
                {
                    _checksum = sum;
                    _buildingCount = count;
                    _buildingsChanged = true;
                }
            }

            Vector3 focus = Focus();
            double[] sun = { sunDir.x, sunDir.y, sunDir.z };
            if (!_busy)
            {
                bool nearOff = _nearMap == null || Math.Abs(focus.x - (_nearMap.OriginX + NearSize * NearTexel * 0.5)) > NearSize * NearTexel * 0.25 ||
                               Math.Abs(focus.z - (_nearMap.OriginZ + NearSize * NearTexel * 0.5)) > NearSize * NearTexel * 0.25;
                bool sunMoved = sunUp && (_sweptSun == null || Angle(sun, _sweptSun) > SunStep) && now >= _nextSun;
                if (_buildingsChanged || _wholeMap == null || nearOff || sunMoved)
                {
                    var job = new Job { Whole = _buildingsChanged || _wholeMap == null, Near = _buildingsChanged || nearOff || _nearMap == null,
                                        FocusX = focus.x, FocusZ = focus.z, Sun = sunUp ? sun : new[] { 0.0, -1.0, 0.0 },
                                        WholeMap = _wholeMap, NearMap = _nearMap };
                    job.SweepWhole = job.Whole || _wholeSweptSun == null || Angle(job.Sun, _wholeSweptSun) > WholeSunStep;
                    if (job.SweepWhole)
                        _wholeSweptSun = job.Sun;
                    if (job.Whole || job.Near)
                    {
                        job.Buildings = Buildings();
                        job.Terrain = Terrain();
                    }
                    _buildingsChanged = false;
                    _nextSun = now + SunEvery;
                    _sweptSun = sun;
                    _busy = true;
                    ThreadPool.QueueUserWorkItem(Work, job);
                }
            }

            if (!publish)
            {
                Release();
            }
            else if (Ready)
            {
                Shader.SetGlobalVector(IdCity, new Vector4(1f, sky ? 1f : 0f, (float)Math.Max(0.0, shafts), shadows ? 1f : 0f));
                Shader.SetGlobalFloat(IdShade, 1f - Mathf.Clamp01(strength));
                _published = true;
            }
        }

        /// <summary>The shaders stop reading it (the textures kept for the next time).</summary>
        public void Release()
        {
            if (!_published)
                return;
            Shader.SetGlobalVector(IdCity, Vector4.zero);
            _published = false;
        }

        public void Destroy()
        {
            Release();
            foreach (Texture2D t in new[] { _near, _nearSun, _whole, _wholeSun })
                if (t != null)
                    UnityEngine.Object.Destroy(t);
            _near = _nearSun = _whole = _wholeSun = null;
        }

        /// <summary>The camera's focus on the ground (CameraController's position), else the main camera's.</summary>
        private static Vector3 Focus()
        {
            CameraController controller = ToolsModifierControl.cameraController;
            if (controller != null)
                return controller.m_currentPosition;
            Camera main = GameCamera.Get();
            return main != null ? main.transform.position : Vector3.zero;
        }

        private static double Angle(double[] a, double[] b)
        {
            double d = a[0] * b[0] + a[1] * b[1] + a[2] * b[2];
            return Math.Acos(Math.Max(-1.0, Math.Min(1.0, d))) * 180.0 / Math.PI;
        }

        /// <summary>What changes a building's place or shape, summed over every building that stands.</summary>
        private static void Checksum(out uint sum, out int count)
        {
            sum = 0u;
            count = 0;
            if (!Singleton<BuildingManager>.exists)
                return;
            Building[] buffer = Singleton<BuildingManager>.instance.m_buildings.m_buffer;
            for (int i = 1; i < buffer.Length; i++)
            {
                Building.Flags flags = buffer[i].m_flags;
                if ((flags & (Building.Flags.Created | Building.Flags.Deleted)) != Building.Flags.Created)
                    continue;
                count++;
                Vector3 p = buffer[i].m_position;
                unchecked
                {
                    sum = sum * 31u + (uint)i * 7u + buffer[i].m_infoIndex + (uint)(int)(p.x * 4f) * 13u + (uint)(int)(p.z * 4f) * 17u +
                          (uint)(int)(p.y * 4f) + ((flags & Building.Flags.Collapsed) != 0 ? 101u : 0u);
                }
            }
        }

        /// <summary>Every standing building's mesh, placed (main thread).</summary>
        private static List<Footprint> Buildings()
        {
            var list = new List<Footprint>();
            if (!Singleton<BuildingManager>.exists)
                return list;
            Building[] buffer = Singleton<BuildingManager>.instance.m_buildings.m_buffer;
            for (int i = 1; i < buffer.Length; i++)
            {
                Building.Flags flags = buffer[i].m_flags;
                if ((flags & (Building.Flags.Created | Building.Flags.Deleted | Building.Flags.Collapsed)) != Building.Flags.Created)
                    continue;
                BuildingInfo info = buffer[i].Info;
                BuildingInfoGen gen = info != null ? info.m_generatedInfo : null;
                if (gen == null || gen.m_heights == null || gen.m_heights.Length < HeightMap.Grid * HeightMap.Grid)
                    continue;
                Vector3 position;
                Quaternion rotation;
                buffer[i].CalculateMeshPosition(out position, out rotation);
                Vector3 ax = rotation * Vector3.right, az = rotation * Vector3.forward;
                list.Add(new Footprint
                {
                    X = position.x, Y = position.y, Z = position.z, AxX = ax.x, AxZ = ax.z, AzX = az.x, AzZ = az.z,
                    MinX = gen.m_min.x, MinZ = gen.m_min.z, MaxX = gen.m_max.x, MaxZ = gen.m_max.z, Heights = gen.m_heights,
                });
            }

            return list;
        }

        private void Work(object state)
        {
            var job = (Job)state;
            var watch = System.Diagnostics.Stopwatch.StartNew();
            try
            {
                Func<float, float, float> terrain = job.Terrain;
                if (job.Whole)
                {
                    LitFloors(job);
                    job.WholeMap = Fill(new HeightMap(WholeSize, WholeTexel, -WholeWidth * 0.5, -WholeWidth * 0.5), job.Buildings, terrain);
                    job.WholeHeight = _wholeHalves = HeightMap.Halves(job.WholeMap.Height, _wholeHalves);
                }

                if (job.Near)
                {
                    job.NearMap = Fill(HeightMap.Centred(NearSize, NearTexel, job.FocusX, job.FocusZ), job.Buildings, terrain);
                    job.NearHeight = _nearHalves = HeightMap.Halves(job.NearMap.Height, _nearHalves);
                }

                // The maps the job sweeps are its own: new ones, or the heights the textures hold (only read).
                if (_wholeRays == null)
                {
                    _wholeRays = new float[HeightMap.ScratchSize(WholeSize)];
                    _nearRays = new float[HeightMap.ScratchSize(NearSize)];
                    _wholeSunHeights = new float[WholeSize * WholeSize];
                    _nearSunHeights = new float[NearSize * NearSize];
                }

                // The whole map's shadow heights only every WholeSunStep (the near one's edge reads
                // them as they stand).
                HeightMap whole = job.WholeMap;
                if (job.SweepWhole)
                {
                    whole = job.WholeMap.SameHeights();
                    whole.SweepSun(job.Sun, null, _wholeSunHeights, _wholeRays);
                    job.WholeSun = _wholeSunHalves = HeightMap.Halves(whole.Sun, _wholeSunHalves);
                }

                HeightMap near = job.NearMap.SameHeights();
                near.SweepSun(job.Sun, whole, _nearSunHeights, _nearRays);
                job.WholeMap = whole;
                job.NearMap = near;
                job.NearSun = _nearSunHalves = HeightMap.Halves(near.Sun, _nearSunHalves);
            }
            catch (Exception e)
            {
                job.Error = e.ToString();
            }

            job.Ms = (float)watch.Elapsed.TotalMilliseconds;
            // The main thread takes it up; the next job only once it has.
            _done = job;
        }

        private void TakeUp(Job job)
        {
            _busy = false;
            if (job.Error != null)
            {
                Log.Error("city: the height field failed -- " + job.Error);
                return;
            }

            if (job.LitArea != null)
            {
                EmitterArea = job.LitArea;
                EmitterAreaY = job.LitAreaY;
                EmitterVersion++;
            }

            if (job.WholeHeight != null)
                _whole = Upload(_whole, WholeSize, job.WholeHeight, "RealLight city (whole map)");
            if (job.NearHeight != null)
                _near = Upload(_near, NearSize, job.NearHeight, "RealLight city (near)");
            if (job.WholeSun != null)
                _wholeSun = Upload(_wholeSun, WholeSize, job.WholeSun, "RealLight city's sun (whole map)");
            _nearSun = Upload(_nearSun, NearSize, job.NearSun, "RealLight city's sun (near)");
            _wholeMap = job.WholeMap;
            _nearMap = job.NearMap;

            Shader.SetGlobalTexture(IdWhole, _whole);
            Shader.SetGlobalTexture(IdWholeSun, _wholeSun);
            Shader.SetGlobalTexture(IdNear, _near);
            Shader.SetGlobalTexture(IdNearSun, _nearSun);
            Shader.SetGlobalVector(IdWholeMap, Mapping(_wholeMap));
            Shader.SetGlobalVector(IdNearMap, Mapping(_nearMap));
            double[] s = _nearMap.SunDirection;
            Shader.SetGlobalVector(IdSun, new Vector4((float)s[0], (float)s[1], (float)s[2], s[1] > 0.0 ? 1f : 0f));

            if (!_loggedFirst || job.Whole || job.Near)
            {
                string what = (job.Whole ? "the whole map " + WholeSize + " x " + WholeTexel.ToString("F2") + " m" : "") +
                              (job.Whole && job.Near ? " and " : "") +
                              (job.Near ? "round the focus " + NearSize + " x " + NearTexel.ToString("F0") + " m (" +
                                          (_nearMap.OriginX + NearSize * NearTexel * 0.5).ToString("F0") + ", " +
                                          (_nearMap.OriginZ + NearSize * NearTexel * 0.5).ToString("F0") + ")" : "");
                string line = "city: the height field of " + (job.Buildings != null ? job.Buildings.Count : 0) + " buildings and the terrain -- " +
                              what + ", the sun's shadow height with it, in " + job.Ms.ToString("F0") + " ms on a worker";
                if (_loggedFirst)
                    Log.Detail(line);
                else
                    Log.Msg(line);
                _loggedFirst = true;
            }
        }

        private static Vector4 Mapping(HeightMap map)
        {
            double x, y, z, w;
            map.Mapping(out x, out y, out z, out w);
            return new Vector4((float)x, (float)y, (float)z, (float)w);
        }

        private static Texture2D Upload(Texture2D texture, int size, byte[] halves, string name)
        {
            if (texture == null)
                texture = new Texture2D(size, size, TextureFormat.RHalf, false, true)
                {
                    name = name, hideFlags = HideFlags.HideAndDontSave, filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp, anisoLevel = 0,
                };
            texture.LoadRawTextureData(halves);
            texture.Apply(false);
            return texture;
        }

        /// <summary>Every building's floor area (CityLights.FloorArea) into CityDome's grid by where it stands (worker).</summary>
        private static void LitFloors(Job job)
        {
            var area = new double[CityDome.Cells * CityDome.Cells];
            var areaY = new double[area.Length];
            foreach (Footprint b in job.Buildings)
            {
                int x = CityDome.CellOf(b.X), z = CityDome.CellOf(b.Z);
                if (x < 0 || z < 0)
                    continue;
                double a = CityLights.FloorArea(b.Heights, b.MinX, b.MinZ, b.MaxX, b.MaxZ);
                area[z * CityDome.Cells + x] += a;
                areaY[z * CityDome.Cells + x] += a * b.Y;
            }

            job.LitArea = area;
            job.LitAreaY = areaY;
        }

        private static HeightMap Fill(HeightMap map, List<Footprint> buildings, Func<float, float, float> terrain)
        {
            map.Terrain(terrain);
            foreach (Footprint b in buildings)
                map.Building(b.X, b.Y, b.Z, b.AxX, b.AxZ, b.AzX, b.AzZ, b.MinX, b.MinZ, b.MaxX, b.MaxZ, b.Heights);
            return map;
        }

        /// <summary>
        /// The ground's height at a world point (m): TerrainManager.SampleDetailHeightSmooth(Vector3)
        /// -- world metres in, metres out (IL: x / 4 + 2160, z / 4 + 2160 into its cell overload, the
        /// result x 1/64), the 4 m detail where the game keeps it (roads' and buildings' flattening),
        /// else its 16 m final heights. NOT the (float, float) overloads: they take the grid's CELLS
        /// and give its raw units (64 a metre) -- read as metres (until 2026-10-26) the city stood
        /// under a field 64 times its height: the whole sky hidden from every point, the shade left
        /// with the sun's leak and the bounce (white road markings orange in the shade), the air
        /// all in shadow.
        /// </summary>
        private static Func<float, float, float> Terrain()
        {
            if (!Singleton<TerrainManager>.exists)
                return (x, z) => 0f;
            TerrainManager terrain = Singleton<TerrainManager>.instance;
            return (x, z) => terrain.SampleDetailHeightSmooth(new Vector3(x, 0f, z));
        }
    }
}
