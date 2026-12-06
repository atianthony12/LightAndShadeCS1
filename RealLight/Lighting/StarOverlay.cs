using System;
using System.Collections.Generic;
using System.Reflection;
using UnityEngine;
using UnityEngine.Rendering;

namespace RealLight.Lighting
{
    /// <summary>
    /// Draws Light and Shade's stars (<see cref="StarSky"/>): RealLight/Stars' Milky Way (pass 0, a cube) and stars (pass 1, a mesh of a
    /// quad per star) from one command buffer on the main camera at the real sky's event, after the real sky's buffer (its pass
    /// leaves the skybox x (1 - its cover)) and before Light and Shade's moon (which keeps itself last there: its alpha hides the stars
    /// behind it). The game's two star layers -- its skybox's space cube (_OuterSpaceIntensity) and its star mesh
    /// (Hidden/DayNight/Stars, _StarIntensity, drawn in DayNightProperties.LateUpdate) -- are set to nothing on their materials in
    /// the Refresh postfix while ours are drawn; the game writes both again every Refresh (IL 2026-11-27: UpdateSkyboxMaterial),
    /// so they come back by themselves.
    /// </summary>
    /// <remarks>
    /// The catalogue is the game's own (Resources "StarsData", read at the first attach). No target, no size read on the CPU: the
    /// stars' width is in the target's own pixels (_ScreenParams), set against the screen's height, so a render of another size
    /// (Dynamic Resolution, Lumina) draws them as wide on the screen.
    /// </remarks>
    public sealed class StarOverlay
    {
        public const string BufferName = "RealLight stars";
        private const string SkyBuffer = NightBaseOverlay.SkyBuffer;

        /// <summary>Stars a mesh: 4 vertices each, under Unity 5.6's 65535.</summary>
        private const int PerMesh = 16000;

        /// <summary>The faint stars' seed (the same sky every load).</summary>
        private const int Seed = 1977;

        /// <summary>A star's Gaussian sigma on a 1080-line screen (pixels): x sqrt(lines / 1080) on others, at least <see cref="LeastSigma"/> in the target's.</summary>
        public const double Sigma1080 = 0.6;

        public const double LeastSigma = 0.5;

        /// <summary>No star is drawn this close to the game's moon (degrees) while Light and Shade's is off: it would show through it.</summary>
        public const double GameMoonMask = 3.5;

        /// <summary>The Milky Way's colour: integrated starlight, B-V 0.8.</summary>
        public static readonly Rgb MilkyWayColour = StarSky.ColourOf(StarSky.TemperatureOf(0.8));

        private static readonly int IdAxisX = Shader.PropertyToID("_RLStarAxisX");
        private static readonly int IdAxisY = Shader.PropertyToID("_RLStarAxisY");
        private static readonly int IdAxisZ = Shader.PropertyToID("_RLStarAxisZ");
        private static readonly int IdSky = Shader.PropertyToID("_RLStarSky");
        private static readonly int IdMoon = Shader.PropertyToID("_RLStarMoon");
        private static readonly int IdMoonMask = Shader.PropertyToID("_RLStarMoonMask");
        private static readonly int IdLevels = Shader.PropertyToID("_RLStarLevels");
        private static readonly int IdTwinkle = Shader.PropertyToID("_RLStarTwinkle");
        private static readonly int IdMilkyWay = Shader.PropertyToID("_RLMilkyWay");
        private static readonly int IdCentre = Shader.PropertyToID("_RLGalaxyCentre");
        private static readonly int IdNinety = Shader.PropertyToID("_RLGalaxyNinety");
        private static readonly int IdPole = Shader.PropertyToID("_RLGalaxyPole");
        private static readonly int IdOuterSpace = Shader.PropertyToID("_OuterSpaceIntensity");
        private static readonly int IdStarIntensity = Shader.PropertyToID("_StarIntensity");

        private static readonly FieldInfo StarsMaterialField =
            typeof(DayNightProperties).GetField("m_StarsMaterial", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);

        private readonly Material _material;
        private readonly Mesh _cube;
        private readonly CommandBuffer _buffer;
        private readonly List<Mesh> _meshes = new List<Mesh>();
        private bool _built;
        private Camera _camera;
        private CameraEvent _event;
        private bool _loggedHidden, _loggedNoMaterial, _loggedFrame;

        private StarOverlay(Shader shader)
        {
            _material = new Material(shader) { name = "RealLightStars", hideFlags = HideFlags.HideAndDontSave };
            _cube = SkyOverlay.Cube("RealLightStarsCube");
            _buffer = new CommandBuffer { name = BufferName };
            _material.SetVector(IdCentre, Vector(StarSky.GalacticCentre));
            _material.SetVector(IdNinety, Vector(StarSky.GalacticNinety));
            _material.SetVector(IdPole, Vector(StarSky.GalacticPole));
        }

        /// <summary>Null when the shader is missing or unsupported here (logged by ShaderBundle): the game's stars stay.</summary>
        public static StarOverlay Create()
        {
            Shader shader = ShaderBundle.Get(ShaderBundle.Stars);
            return shader != null ? new StarOverlay(shader) : null;
        }

        public bool Attached
        {
            get { return _camera != null; }
        }

        /// <summary>The catalogue's stars read and the faint ones made (counts, for the log).</summary>
        public int CatalogueStars { get; private set; }

        public int FaintStars { get; private set; }

        /// <summary>What the last frame drew with (the log's stars line).</summary>
        public StarSky.Night Night { get; private set; }

        /// <summary>The stars' own frame in the world (the catalogue's axes), the last frame's.</summary>
        public Vector3 AxisX { get; private set; }

        public Vector3 AxisY { get; private set; }

        public Vector3 AxisZ { get; private set; }

        /// <summary>The catalogue read (for the log's count of stars seen): its stars, the faint ones after them.</summary>
        public List<StarSky.Star> Stars { get; private set; }

        /// <summary>On this camera (the main one), after the real sky at its event; the meshes built the first time.</summary>
        public void Attach(Camera camera)
        {
            if (camera == null)
            {
                Detach();
                return;
            }

            if (!_built)
                Build();

            CameraEvent at = camera.clearFlags == CameraClearFlags.Skybox ? CameraEvent.AfterSkybox : CameraEvent.BeforeImageEffectsOpaque;
            if (camera != _camera || at != _event)
            {
                Detach();
                camera.AddCommandBuffer(at, _buffer);
                _camera = camera;
                _event = at;
                Log.Msg("stars: Light and Shade's stars are drawn on '" + camera.name + "' at " + at + " -- " + CatalogueStars + " from the game's catalogue (" +
                        "the Yale Bright Star Catalogue) and " + FaintStars + " fainter ones made, each seen by the night's limiting magnitude; the " +
                        "Milky Way by its contrast; the game's stars hidden");
            }

            KeepAfterSky();
        }

        public void Detach()
        {
            if (_camera == null)
                return;
            try
            {
                _camera.RemoveCommandBuffer(_event, _buffer);
            }
            catch (Exception)
            {
                // A camera destroyed with the city takes its buffers with it.
            }

            _camera = null;
        }

        /// <summary>
        /// Every frame the game lights (its Refresh postfix) while the stars are wanted: where the sky stands, what lights it, how a
        /// star is shown; the game's stars hidden.
        /// </summary>
        /// <param name="game">The game's day and night, as it wrote this frame.</param>
        /// <param name="cycles">The game's days and nights so far.</param>
        /// <param name="night">The sky's light (StarSky.SkyAt's terms).</param>
        /// <param name="atLimit">A star at the limit's radiance (StarSky.Over, the brightness slider in).</param>
        /// <param name="cap">The brightest's.</param>
        /// <param name="milkyWay">The Milky Way at contrast 1 (its slider in).</param>
        /// <param name="twinkle">The twinkle slider (1 = as fitted).</param>
        /// <param name="gate">0..1: how much of them is drawn.</param>
        /// <param name="moonMask">No star within this many degrees of the moon (<see cref="StarSky.Night"/>'s): its disc.</param>
        public void Apply(DayNightProperties game, double cycles, StarSky.Night night, double atLimit, double cap, double milkyWay, double twinkle,
                          double gate, double moonMask)
        {
            // The game's sun turn (MoonOverlay's), and the catalogue's axes in it (StarSky.Axes).
            Quaternion pole = Quaternion.Euler(0f, game.m_Longitude, game.m_Latitude);
            Quaternion turn = pole * Quaternion.Euler(game.m_TimeOfDay * 360f / 24f - 90f, 0f, 0f);
            double ra = StarSky.SunRightAscension(cycles);
            double[] ax, ay, az;
            StarSky.Axes(ra, out ax, out ay, out az);
            AxisX = turn * Vector3Of(ax);
            AxisY = turn * Vector3Of(ay);
            AxisZ = turn * Vector3Of(az);
            Night = night;

            if (!_loggedFrame)
            {
                // The sun's own place in the catalogue's frame (RA ra, Dec 0) must land on the game's sun.
                double a = ra * Math.PI / 180.0;
                Vector3 sun = (AxisX * (float)Math.Cos(a) + AxisY * (float)Math.Sin(a)).normalized;
                float off = Vector3.Angle(sun, game.sunDir.normalized);
                _loggedFrame = true;
                Log.Msg("stars: the sky's frame -- the sun at RA " + ra.ToString("F1") + " deg lands " + off.ToString("F3") + " deg from the game's sun; the " +
                        "celestial pole " + (Math.Asin(Mathf.Clamp(AxisZ.y, -1f, 1f)) * 180.0 / Math.PI).ToString("F1") + " deg up (latitude " +
                        game.m_Latitude.ToString("F1") + ")");
            }

            _material.SetVector(IdAxisX, AxisX);
            _material.SetVector(IdAxisY, AxisY);
            _material.SetVector(IdAxisZ, AxisZ);
            _material.SetVector(IdSky, new Vector4((float)night.Twilight, (float)night.Pollution, (float)StarSky.Nanolamberts(StarSky.DarkSkyZenith), (float)StarSky.Extinction));
            _material.SetVector(IdMoon, new Vector4((float)night.MoonX, (float)night.MoonY, (float)night.MoonZ, (float)night.MoonPhase));
            float lines = Mathf.Max(1f, Screen.height);
            _material.SetVector(IdMoonMask, new Vector4(night.MoonOn ? 1f : 0f, moonMask > 0.0 ? (float)Math.Cos(moonMask * Math.PI / 180.0) : 2f, lines, (float)LeastSigma));
            _material.SetVector(IdLevels, new Vector4((float)atLimit, (float)cap, (float)StarSky.Brightest, (float)(Sigma1080 * Math.Sqrt(lines / 1080.0))));
            _material.SetVector(IdTwinkle, new Vector4((float)(0.08 * Math.Max(0.0, twinkle)), (float)(0.6 * Math.Max(0.0, twinkle)), Time.realtimeSinceStartup % 3600f,
                                                       (float)Math.Max(0.0, Math.Min(1.0, gate))));
            Rgb mw = MilkyWayColour * Math.Max(0.0, milkyWay);
            _material.SetVector(IdMilkyWay, new Vector4((float)mw.R, (float)mw.G, (float)mw.B, (float)StarSky.MilkyWayPeak));

            HideGameStars(game);
        }

        private void HideGameStars(DayNightProperties game)
        {
            Material sky = RenderSettings.skybox;
            if (sky != null && sky.HasProperty(IdOuterSpace))
                sky.SetFloat(IdOuterSpace, 0f);

            Material stars = StarsMaterialField != null ? StarsMaterialField.GetValue(game) as Material : null;
            if (stars != null)
                stars.SetFloat(IdStarIntensity, 0f);
            else if (!_loggedNoMaterial && StarsMaterialField == null)
            {
                _loggedNoMaterial = true;
                Log.Warn("stars: the game's star mesh material (DayNightProperties.m_StarsMaterial) not found; its stars may show with ours");
            }

            if (!_loggedHidden)
            {
                _loggedHidden = true;
                Log.Msg("stars: the game's stars hidden ('" + (sky != null ? sky.name : "no skybox") + "' space cube x0" + (stars != null ? ", its star mesh x0" : ", no star mesh yet") +
                        "; both given back by the game's next Refresh once ours are off)");
            }
        }

        /// <summary>The catalogue from the game's resources, the faint stars, the meshes and the buffer.</summary>
        private void Build()
        {
            _built = true;
            var stars = new List<StarSky.Star>();
            try
            {
                var asset = Resources.Load<TextAsset>("StarsData");
                if (asset != null)
                    stars.AddRange(StarSky.ReadCatalogue(asset.bytes));
            }
            catch (Exception e)
            {
                Log.Warn("stars: the game's catalogue could not be read -- " + e.Message);
            }

            CatalogueStars = stars.Count;
            if (CatalogueStars == 0)
                Log.Warn("stars: no catalogue in the game's resources (StarsData); only the faint stars and the Milky Way");
            List<StarSky.Star> faint = StarSky.Faint(Seed);
            FaintStars = faint.Count;
            stars.AddRange(faint);
            Stars = stars;

            _buffer.Clear();
            _buffer.DrawMesh(_cube, Matrix4x4.identity, _material, 0, 0);
            for (int start = 0; start < stars.Count; start += PerMesh)
            {
                Mesh mesh = MeshOf(stars, start, Math.Min(PerMesh, stars.Count - start), "RealLightStars" + _meshes.Count);
                _meshes.Add(mesh);
                _buffer.DrawMesh(mesh, Matrix4x4.identity, _material, 0, 1);
            }
        }

        private static Mesh MeshOf(List<StarSky.Star> stars, int start, int count, string name)
        {
            var vertices = new Vector3[count * 4];
            var corners = new Vector2[count * 4];
            var data = new Vector2[count * 4];
            var colours = new Vector2[count * 4];
            var triangles = new int[count * 6];
            Vector2[] corner = { new Vector2(-1f, -1f), new Vector2(1f, -1f), new Vector2(1f, 1f), new Vector2(-1f, 1f) };
            for (int i = 0; i < count; i++)
            {
                StarSky.Star s = stars[start + i];
                var dir = new Vector3((float)s.X, (float)s.Y, (float)s.Z);
                var star = new Vector2((float)s.Magnitude, (float)s.Phase);
                var colour = new Vector2((float)s.Colour.R, (float)s.Colour.B);
                for (int k = 0; k < 4; k++)
                {
                    vertices[i * 4 + k] = dir;
                    corners[i * 4 + k] = corner[k];
                    data[i * 4 + k] = star;
                    colours[i * 4 + k] = colour;
                }

                triangles[i * 6] = i * 4;
                triangles[i * 6 + 1] = i * 4 + 1;
                triangles[i * 6 + 2] = i * 4 + 2;
                triangles[i * 6 + 3] = i * 4;
                triangles[i * 6 + 4] = i * 4 + 2;
                triangles[i * 6 + 5] = i * 4 + 3;
            }

            var mesh = new Mesh { name = name, hideFlags = HideFlags.HideAndDontSave };
            mesh.vertices = vertices;
            mesh.uv = corners;
            mesh.uv2 = data;
            mesh.uv3 = colours;
            mesh.triangles = triangles;
            mesh.bounds = new Bounds(Vector3.zero, Vector3.one * 1e6f);
            return mesh;
        }

        /// <summary>After the real sky's buffer at its event (Unity only appends: taken off and added again when the sky's came after it).</summary>
        private void KeepAfterSky()
        {
            try
            {
                CommandBuffer[] there = _camera.GetCommandBuffers(_event);
                int sky = -1, self = -1;
                for (int i = 0; i < there.Length; i++)
                {
                    if (there[i].name == SkyBuffer)
                        sky = i;
                    else if (there[i].name == BufferName)
                        self = i;
                }

                if (sky < 0 || self < 0 || self > sky)
                    return;
                _camera.RemoveCommandBuffer(_event, _buffer);
                _camera.AddCommandBuffer(_event, _buffer);
            }
            catch (Exception e)
            {
                Log.Warn("stars: could not keep after the real sky -- " + e.Message);
            }
        }

        public void Destroy()
        {
            Detach();
            _buffer.Release();
            UnityEngine.Object.Destroy(_material);
            UnityEngine.Object.Destroy(_cube);
            foreach (Mesh mesh in _meshes)
                UnityEngine.Object.Destroy(mesh);
            _meshes.Clear();
        }

        private static Vector4 Vector(double[] v)
        {
            return new Vector4((float)v[0], (float)v[1], (float)v[2], 0f);
        }

        private static Vector3 Vector3Of(double[] v)
        {
            return new Vector3((float)v[0], (float)v[1], (float)v[2]);
        }
    }
}
