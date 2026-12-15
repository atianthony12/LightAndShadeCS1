using System.Collections.Generic;
using ColossalFramework;
using UnityEngine;

namespace RealLight.Lighting
{
    /// <summary>
    /// Materials by pixel: game materials moved onto Light and Shade's hand translations of the game's own shaders
    /// (BuildingSurface.shader, Ports\), which also say each surface's roughness in the normals' alpha for
    /// RealLight/Materials to read. Part by part, each behind its row: near buildings with the master row,
    /// far buildings, the other building shaders, vehicles, props.
    /// </summary>
    /// <remarks>
    /// The translations hold INFOMODE_OFF SHADING only, so LightController gives everything back in an
    /// info view and on snow. The shaders are loaded with the first swap and unloaded with the city: they
    /// carry the game's names, and a later city's assets, looking shaders up by name while they load, must
    /// not find them. A swap keeps the material's object, keywords (MULTI_INSTANCE on the LOD copies),
    /// properties and queue, so other mods that hold it or read it by name see nothing change.
    ///
    /// The LOD copies (m_lodMaterialCombined) are made at load from the LOD material and keep the shader it
    /// had then: a swap of m_material never reaches them, they are swapped apart.
    /// </remarks>
    public sealed class PortedMaterials
    {
        public enum Part
        {
            Near,
            Far,
            Other,
            Vehicles,
            Props,
        }

        public const int Parts = 5;

        public const string GameShader = "Custom/Buildings/Building/Default";

        /// <summary>The render group's shader, far past the LOD buildings.</summary>
        public const string GroupShader = "Custom/Buildings/Group/Default";

        private static readonly int IdChannel = Shader.PropertyToID("_RLBuildingChannel");
        private static readonly int IdReflection = Shader.PropertyToID("_RLBuildingReflection");
        private static readonly int IdRelief = Shader.PropertyToID("_RLBuildingRelief");
        private static readonly int IdReliefGates = Shader.PropertyToID("_RLReliefGates");
        private static readonly int IdReliefDebug = Shader.PropertyToID("_RLReliefDebug");

        /// <summary>
        /// Relief at 100%: the normal's tilt per unit of height step from one pixel to the next. The
        /// author's, by eye in game (2026-11-06, a sun of 20 deg: "even at 300% it's a bit mild"): 300% of the
        /// first value, 2.5. That one came from a simulation on the castle pair's finished picture, whose
        /// steps (light, grain) are larger than the raw texture's: it never held in game.
        /// </summary>
        public const float ReliefTilt = 7.5f;

        /// <summary>
        /// The relief's gates' defaults (RLReliefGate in Ports\RLSurface.cginc): how much an asset's own normal map
        /// turns the relief off (1 = all), the own normal's tilt (|xy|) where that starts and where it is complete, and
        /// how much a lit area (the ACI map's illumination) turns it off. The tilts are a first guess: a flat map's
        /// compression noise is ~0.02-0.04, a strong map 0.3-0.6.
        /// </summary>
        public const float ReliefOwnStrength = 1f, ReliefOwnFrom = 0.15f, ReliefOwnTo = 0.45f, ReliefLitStrength = 1f;

        // What the shaders get: the defaults until SetReliefGates says otherwise (kept across cities and instances).
        private static Vector4 _reliefGates = new Vector4(ReliefOwnStrength, ReliefOwnFrom, ReliefOwnTo, ReliefLitStrength);
        private static bool _reliefDebug;

        private struct Swapped
        {
            public Material Material;
            public Shader Shader;
            public int Queue;
        }

        private readonly List<Swapped>[] _swapped = new List<Swapped>[Parts];
        private readonly bool[] _attached = new bool[Parts];
        private readonly HashSet<Material> _seen = new HashSet<Material>();
        // Each shader's name read once (2026-12-12): Shader.name makes a new string at every call, and a part's scan asked it
        // twice for each of up to ~5000 materials at every swap -- an info view swaps everything back and again.
        private readonly Dictionary<Shader, string> _names = new Dictionary<Shader, string>();
        private Dictionary<string, Shader> _shaders;
        private AssetBundle _bundle;
        private bool _failed;
        private float _channel;

        public PortedMaterials()
        {
            for (int i = 0; i < Parts; i++)
                _swapped[i] = new List<Swapped>();
            // Before any relief is drawn (SetRelief comes after this): the gates as they stand, the defaults at first.
            PushReliefGates();
        }

        /// <summary>Any part on.</summary>
        public bool Attached
        {
            get
            {
                for (int i = 0; i < Parts; i++)
                {
                    if (_attached[i])
                        return true;
                }
                return false;
            }
        }

        /// <summary>The port check has the materials: LightController leaves them alone.</summary>
        public bool Checking { get; private set; }

        /// <summary>A line for the log: how many materials each part has moved.</summary>
        public string Line
        {
            get
            {
                string[] names = { "near", "far", "other", "vehicles", "props" };
                var parts = new List<string>();
                for (int i = 0; i < Parts; i++)
                {
                    if (_attached[i])
                        parts.Add(names[i] + " " + _swapped[i].Count);
                }
                return string.Join(", ", parts.ToArray());
            }
        }

        /// <summary>This part moved or given back.</summary>
        public void Want(Part part, bool on)
        {
            if (Checking)
                return;
            if (on)
                Attach(part);
            else
                GiveBack(part);
            Shader.SetGlobalFloat(IdChannel, Attached ? 1f : 0f);
        }

        private void Attach(Part part)
        {
            if (_attached[(int)part] || _failed || !Load())
                return;

            var watch = System.Diagnostics.Stopwatch.StartNew();
            _seen.Clear();
            switch (part)
            {
                case Part.Near:
                    Buildings(part, false);
                    break;
                case Part.Far:
                    Buildings(part, true);
                    Group();
                    break;
                case Part.Other:
                    Buildings(part, false);
                    break;
                case Part.Vehicles:
                    Vehicles();
                    break;
                case Part.Props:
                    Props();
                    break;
            }
            _attached[(int)part] = true;
            Log.Msg("materials by pixel: " + part + ": " + _swapped[(int)part].Count + " materials on Light and Shade's copies of the game's shaders, in " +
                    watch.ElapsedMilliseconds + " ms");
        }

        private bool Load()
        {
            if (_shaders != null)
                return true;

            _shaders = ShaderBundle.LoadPorts(out _bundle);
            if (_shaders != null && _shaders.Count > 0)
                return true;

            _failed = true;
            _shaders = null;
            Log.Warn("materials by pixel: no ported shaders on this platform; everything keeps the game's.");
            return false;
        }

        /// <summary>
        /// How much the layer draws of these surfaces, 0..1: the game's own dry reflection and highlight
        /// keep the rest (at night, with the layer gone, all of them). Without this the sky comes twice.
        /// </summary>
        public void LayerDraws(double share)
        {
            if (!Checking)
                Shader.SetGlobalFloat(IdReflection, 1f - Mathf.Clamp01((float)share));
        }

        /// <summary>Relief from the textures at this share of <see cref="ReliefTilt"/>; 0 none.</summary>
        public void SetRelief(double share)
        {
            if (!Checking)
                Shader.SetGlobalFloat(IdRelief, ReliefTilt * Mathf.Max(0f, (float)share));
            PushReliefGates();
        }

        /// <summary>
        /// The relief's two gates and its debug tint (globals only: the ported shaders' Properties stay the game's).
        /// ownStrength 0..1: how much an asset's own normal map turns the relief off, fading in from the own normal's
        /// tilt ownFrom to ownTo; litStrength 0..1: how much a lit area (the ACI map's illumination) turns it off.
        /// 0 and 0 = the relief exactly as before the gates. debug: the final pass tints magenta what the gates
        /// took away (only while the relief is on). Static: callable before or after a city's instance exists;
        /// the values are kept and pushed again by each new instance and each <see cref="SetRelief"/>.
        /// </summary>
        public static void SetReliefGates(float ownStrength, float ownFrom, float ownTo, float litStrength, bool debug)
        {
            // Strengths past 1 would turn the relief over; the shader holds a zero fade width off 0 itself.
            _reliefGates = new Vector4(Mathf.Clamp01(ownStrength), Mathf.Max(0f, ownFrom), Mathf.Max(0f, ownTo), Mathf.Clamp01(litStrength));
            _reliefDebug = debug;
            PushReliefGates();
        }

        private static void PushReliefGates()
        {
            Shader.SetGlobalVector(IdReliefGates, _reliefGates);
            Shader.SetGlobalFloat(IdReliefDebug, _reliefDebug ? 1f : 0f);
        }

        // Which names belong to which part; a name with no translation in the bundle is simply left.
        private static bool Belongs(Part part, string name)
        {
            switch (part)
            {
                case Part.Near:
                case Part.Far:
                    return name == GameShader;
                case Part.Other:
                    return name != GameShader && name.StartsWith("Custom/Buildings/Building/");
                case Part.Vehicles:
                    return name.StartsWith("Custom/Vehicles/Vehicle/");
                case Part.Props:
                    return name.StartsWith("Custom/Props/Prop/");
                default:
                    return false;
            }
        }

        private void Buildings(Part part, bool far)
        {
            uint count = (uint)PrefabCollection<BuildingInfo>.LoadedCount();
            for (uint i = 0; i < count; i++)
            {
                BuildingInfo info = PrefabCollection<BuildingInfo>.GetLoaded(i);
                if (info == null)
                    continue;
                Swap(part, far ? info.m_lodMaterialCombined : info.m_material);
                if (info.m_subMeshes == null)
                    continue;
                foreach (BuildingInfo.MeshInfo mesh in info.m_subMeshes)
                {
                    var sub = mesh.m_subInfo as BuildingInfoSub;
                    if (sub != null)
                        Swap(part, far ? sub.m_lodMaterialCombined : sub.m_material);
                }
            }
        }

        private void Group()
        {
            Material[] layers = Singleton<RenderManager>.instance.m_groupLayerMaterials;
            if (layers == null)
                return;
            // BuildingManager's layer index is private: its shader's name says which it is.
            foreach (Material material in layers)
            {
                if (material != null && material.shader != null && material.shader.name == GroupShader)
                    Move(Part.Far, material);
            }
        }

        private void Vehicles()
        {
            uint count = (uint)PrefabCollection<VehicleInfo>.LoadedCount();
            for (uint i = 0; i < count; i++)
            {
                VehicleInfo info = PrefabCollection<VehicleInfo>.GetLoaded(i);
                if (info == null)
                    continue;
                Swap(Part.Vehicles, info.m_material);
                Swap(Part.Vehicles, info.m_lodMaterialCombined);
                if (info.m_subMeshes == null)
                    continue;
                foreach (VehicleInfo.MeshInfo mesh in info.m_subMeshes)
                {
                    var sub = mesh.m_subInfo as VehicleInfoSub;
                    if (sub == null)
                        continue;
                    Swap(Part.Vehicles, sub.m_material);
                    Swap(Part.Vehicles, sub.m_lodMaterialCombined);
                }
            }
        }

        private void Props()
        {
            uint count = (uint)PrefabCollection<PropInfo>.LoadedCount();
            for (uint i = 0; i < count; i++)
            {
                PropInfo info = PrefabCollection<PropInfo>.GetLoaded(i);
                if (info == null)
                    continue;
                Swap(Part.Props, info.m_material);
                Swap(Part.Props, info.m_lodMaterialCombined);
            }
        }

        private string NameOf(Shader shader)
        {
            string name;
            if (!_names.TryGetValue(shader, out name))
            {
                name = shader.name;
                _names[shader] = name;
            }
            return name;
        }

        private void Swap(Part part, Material material)
        {
            if (material == null || !_seen.Add(material))
                return;
            Shader own = material.shader;
            if (own == null)
                return;
            if (Belongs(part, NameOf(own)))
                Move(part, material, own);
        }

        private void Move(Part part, Material material)
        {
            Shader own = material.shader;
            if (own != null)
                Move(part, material, own);
        }

        private void Move(Part part, Material material, Shader own)
        {
            Shader shader;
            if (!_shaders.TryGetValue(NameOf(own), out shader) || own == shader)
                return;

            int queue = material.renderQueue;
            _swapped[(int)part].Add(new Swapped { Material = material, Shader = own, Queue = queue });
            material.shader = shader;
            material.renderQueue = queue;
        }

        private void GiveBack(Part part)
        {
            if (!_attached[(int)part])
                return;

            var watch = System.Diagnostics.Stopwatch.StartNew();
            List<Swapped> list = _swapped[(int)part];
            foreach (Swapped s in list)
            {
                if (s.Material == null)
                    continue;
                s.Material.shader = s.Shader;
                s.Material.renderQueue = s.Queue;
            }
            Log.Msg("materials by pixel: " + part + ": " + list.Count + " materials given back to the game's shaders, in " + watch.ElapsedMilliseconds + " ms");
            list.Clear();
            _attached[(int)part] = false;
        }

        public void GiveBack()
        {
            if (Checking)
                return;
            for (int i = 0; i < Parts; i++)
                GiveBack((Part)i);
            Shader.SetGlobalFloat(IdChannel, 0f);
        }

        /// <summary>
        /// The port check takes over: everything back, channel and relief off, so that a part moved now
        /// draws what the game draws. <see cref="CheckPart"/> moves one part at a time.
        /// </summary>
        public void BeginCheck()
        {
            GiveBack();
            Checking = true;
            _channel = 0f;
            Shader.SetGlobalFloat(IdChannel, _channel);
            Shader.SetGlobalFloat(IdRelief, 0f);
            Shader.SetGlobalFloat(IdReflection, 1f);
        }

        public int CheckPart(Part part, bool on)
        {
            if (on)
                Attach(part);
            else
                GiveBack(part);
            return _swapped[(int)part].Count;
        }

        public void EndCheck()
        {
            Checking = false;
            GiveBack();
        }

        /// <summary>At the city's end: everything given back and the shaders unloaded (see the remarks).</summary>
        public void Destroy()
        {
            Checking = false;
            GiveBack();
            _shaders = null;
            if (_bundle != null)
            {
                _bundle.Unload(true);
                _bundle = null;
            }
        }
    }
}
