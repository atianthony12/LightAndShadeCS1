using UnityEngine;

namespace RealLight.Lighting
{
    /// <summary>
    /// What a sky cube was last drawn from, where a hidden camera still draws it (Metal: <see cref="CubeFaces.Tested"/>): each
    /// draw stalls the main thread there (14-33 ms on an M3 Max, measured by thedevdavid, who found it and made the cubes skip
    /// the draws nothing had changed for: LightAndShadeCS1 pull request 3, 2026-12-16). Compared are the globals the cubes' own
    /// shaders read (RealSky.cginc, SkyLight.cginc, SkyReflection.shader), not RenderSettings.sun: with none set, as in every
    /// scene of the game, Unity returns the BRIGHTEST directional light, the moon from dusk on, while the real sky is still drawn
    /// by the sun. tools\test-cube-faces.ps1 checks that every global of those shaders is listed here and that each one counts.
    /// Only UnityEngine here: the editor test compiles this very file.
    /// </summary>
    public sealed class CubeInputs
    {
        /// <summary>Drawn again after this long whatever the inputs say (seconds).</summary>
        public const float MaxIdle = 4f;

        /// <summary>A value has changed when it moved by this share of itself.</summary>
        public const float Share = 0.005f;

        /// <summary>
        /// The sun's turn (degrees) the cube is kept through: 0.36 with the sun over <see cref="LowSun"/> degrees, where the sky
        /// changes by 3% at most over it; nearly none under, where it changes by up to 18% at 2 degrees and doubles at -6.
        /// </summary>
        public const float SunTurn = 0.36f, LowSunTurn = 0.02f, LowSun = 20f;

        public const string Sun = "_RLSunDir", Atmosphere = "_RLAtmo";

        /// <summary>The sky's, read by both shaders.</summary>
        public static readonly string[] Sky =
        {
            Atmosphere, "_RLSkyA", "_RLSkyB", "_RLSkyC", "_RLSkyD", "_RLSkyE", "_RLSkyF", "_RLSkyG", "_RLSkyH", "_RLSkyI",
            "_RLSkyRad", "_RLRow0", "_RLRow1", "_RLRow2", "_RLCie", "_RLCie2", "_RLSkyStyle", "_RLSeaCloud",
        };

        /// <summary>RealLight/SkyReflection's own.</summary>
        public static readonly string[] Reflection = { "_RLReflSky", "_RLReflCity", "_RLReflGain" };

        /// <summary>One atmosphere's tables: new textures each time they are built.</summary>
        public static readonly string[] Tables = { "_RLAtmoTransmittance", "_RLAtmoScattering", "_RLAtmoSingleMie" };

        private static readonly int IdSun = Shader.PropertyToID(Sun), IdAtmosphere = Shader.PropertyToID(Atmosphere);

        private readonly int[] _ids;
        private readonly Vector4[] _values;
        private readonly int[] _tableIds;
        private readonly Texture[] _tables;
        private Vector4 _sun;
        private float _at;
        private bool _valid;
        private int _asked, _drawn;

        /// <param name="own">The shader's own globals beside the sky's (null: none).</param>
        public CubeInputs(string[] own)
        {
            int more = own != null ? own.Length : 0;
            _ids = new int[Sky.Length + more];
            for (int i = 0; i < _ids.Length; i++)
                _ids[i] = Shader.PropertyToID(i < Sky.Length ? Sky[i] : own[i - Sky.Length]);
            _values = new Vector4[_ids.Length];
            _tableIds = new int[Tables.Length];
            for (int i = 0; i < _tableIds.Length; i++)
                _tableIds[i] = Shader.PropertyToID(Tables[i]);
            _tables = new Texture[_tableIds.Length];
        }

        /// <summary>For the log: how often a due cube was really drawn since the city loaded.</summary>
        public string Line
        {
            get { return "drawn " + _drawn + " of the " + _asked + " times due"; }
        }

        /// <summary>Whether a cube drawn now would be the one drawn last (the globals as they stand). Asked once each time the cube is due.</summary>
        public bool Same(float now)
        {
            _asked++;
            if (!_valid || now - _at >= MaxIdle || !SameSun(Shader.GetGlobalVector(IdSun), _sun))
                return false;

            for (int i = 0; i < _ids.Length; i++)
            {
                if (!Close(Read(_ids[i]), _values[i]))
                    return false;
            }

            for (int i = 0; i < _tableIds.Length; i++)
            {
                if (Shader.GetGlobalTexture(_tableIds[i]) != _tables[i])
                    return false;
            }

            return true;
        }

        /// <summary>The cube has just been drawn from the globals as they stand.</summary>
        public void Drawn(float now)
        {
            _drawn++;
            _valid = true;
            _at = now;
            _sun = Shader.GetGlobalVector(IdSun);
            for (int i = 0; i < _ids.Length; i++)
                _values[i] = Read(_ids[i]);
            for (int i = 0; i < _tableIds.Length; i++)
                _tables[i] = Shader.GetGlobalTexture(_tableIds[i]);
        }

        /// <summary>The next draw is due whatever the globals say.</summary>
        public void Forget()
        {
            _valid = false;
            for (int i = 0; i < _tables.Length; i++)
                _tables[i] = null;
        }

        /// <summary>The camera's height (_RLAtmo.z, in steps of 50 m) is left out: it hardly shows in the sky, and zooming would redraw.</summary>
        private static Vector4 Read(int id)
        {
            Vector4 v = Shader.GetGlobalVector(id);
            if (id == IdAtmosphere)
                v.z = 0f;
            return v;
        }

        private static bool SameSun(Vector4 a, Vector4 b)
        {
            // By the chord: a dot product of unit vectors has no digits left at these angles. w is the sky's cover, not the sun's.
            float x = a.x - b.x, y = a.y - b.y, z = a.z - b.z;
            float turn = (a.y > Mathf.Sin(LowSun * Mathf.Deg2Rad) ? SunTurn : LowSunTurn) * Mathf.Deg2Rad;
            return x * x + y * y + z * z <= turn * turn;
        }

        private static bool Close(Vector4 a, Vector4 b)
        {
            return Close(a.x, b.x) && Close(a.y, b.y) && Close(a.z, b.z) && Close(a.w, b.w);
        }

        private static bool Close(float a, float b)
        {
            return Mathf.Abs(a - b) <= Share * Mathf.Max(Mathf.Abs(a), Mathf.Abs(b)) + 1e-9f;
        }
    }
}
