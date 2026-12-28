using System;
using ColossalFramework;
using UnityEngine;

namespace RealLight.Lighting
{
    /// <summary>
    /// The look of the halos round lamps and vehicles' lights (RealLight/LightHalo.shader), as the shader takes it: Volumetric
    /// Weather's, at the author's values under this mod's sky (its LightAndShadeDefaults over its own defaults, read from their
    /// log of 2026-12-27), so a player without that mod sees the same lamps. Not quite the same vehicles: that mod's
    /// halos still get this mod's marks and longer ranges, so its glow round a car's lights shows from behind too, and a far high beam's
    /// is stronger (test-halo-shader.ps1 prints both). PURE.
    /// </summary>
    public struct HaloLook
    {
        /// <summary>The glow's strength, its falloff's exponent, its radius (all x the game's), the strength for vehicles' lights.</summary>
        public Vector4 Halo;

        /// <summary>Metres a lamp is near within (none past twice that), and what its strength, exponent and radius are multiplied by there.</summary>
        public Vector4 Near;

        /// <summary>The close glare: strength, size, metres it is seen from, 1 = it grows with fog and rain.</summary>
        public Vector4 Glare;

        /// <summary>The flare's strength near, far, on vehicles' lights (0 none), and its rays' thickness.</summary>
        public Vector4 Flare;

        /// <summary>The flare's rays' length near, far, on vehicles' lights.</summary>
        public Vector4 FlareSize;

        /// <summary>Its long spikes against its fine rays (1 both), and how many.</summary>
        public Vector4 Spikes;

        /// <summary>The game's own halos.</summary>
        public static readonly HaloLook Game = new HaloLook
        {
            Halo = new Vector4(1f, 1f, 1f, 1f),
            Near = new Vector4(0f, 1f, 1f, 1f),
            Glare = new Vector4(0f, 1f, 0f, 0f),
            Flare = new Vector4(0f, 0f, 0f, 1f),
            FlareSize = new Vector4(1f, 1f, 1f, 0f),
            Spikes = new Vector4(1f, 6f, 0f, 0f),
        };

        /// <summary>Small and crisp: Volumetric Weather's under Light and Shade's sky.</summary>
        public static readonly HaloLook Small = new HaloLook
        {
            Halo = new Vector4(3f, 6f, 0.4f, 2.4f),
            Near = new Vector4(470f, 2f, 3f, 0.1f),
            Glare = new Vector4(0.15f, 0.7f, 600f, 1f),
            Flare = new Vector4(1f, 0.6f, 0.3f, 0.5f),
            FlareSize = new Vector4(0.4f, 0.65f, 0.6f, 0f),
            Spikes = new Vector4(1f, 6f, 0f, 0f),
        };
    }

    /// <summary>
    /// The halos in the air round the game's lights (2026-12-27; the author, without Volumetric Weather: "the light halos are
    /// massive ... why not include the light halo shader fix from VW in LS?"). Our shader (LightHalo.shader, the game's name kept)
    /// on LightSystem's own two halo materials: m_lightMaterialVolume (vehicles' lights, lamps drawn one by one) and
    /// m_lightMaterialVolumeGroup, the one material every area's light layer holds (RenderGroup / MegaRenderGroup.UpdateMesh
    /// copy the reference), so an area built again never shows the game's for a frame. The lamps on water
    /// (m_lightFloatingMaterialVolumeGroup, another shader) stay the game's.
    /// </summary>
    /// <remarks>
    /// Held whatever the Small lamp halos row says, for this mod's own fault: LightSystem.DrawLight gives the halo the same range
    /// and leak as the light on the ground, and Lamp range, Headlight range and the vehicles' marks (LampScale) made the game's
    /// halos up to 3.3 times as wide and 2 to 4 times as strong all round. The shader takes them back off; row off = the game's halos.
    ///
    /// ONE MOD AT A TIME. Volumetric Weather puts materials OF ITS OWN in those two fields (its HaloOverride) while its halos are
    /// on. Only a material that has the game's halo shader is ever taken here, so its are never touched; ours is given back the
    /// frame theirs is seen, and taken again when it lets go. It looks for the game's material by its shader's name, which ours
    /// keeps, and changes the shader on a copy: whichever mod comes first, it finds what it expects and gives back what it
    /// took. No switch of either mod is read by the other.
    /// </remarks>
    public sealed class HaloLight
    {
        /// <summary>Another mod draws both kinds of halos (Volumetric Weather with its halos on): the row is grey.</summary>
        public static bool AnotherModDraws { get; private set; }

        private static readonly int IdHalo = Shader.PropertyToID("_RLHalo");
        private static readonly int IdNear = Shader.PropertyToID("_RLHaloNear");
        private static readonly int IdGlare = Shader.PropertyToID("_RLHaloGlare");
        private static readonly int IdFlare = Shader.PropertyToID("_RLHaloFlare");
        private static readonly int IdFlareSize = Shader.PropertyToID("_RLHaloFlareSize");
        private static readonly int IdSpikes = Shader.PropertyToID("_RLHaloSpikes");
        private static readonly int IdReach = Shader.PropertyToID("_RLHaloReach");

        private readonly Shader _shader;
        private readonly Held _single = new Held("lights drawn one by one (vehicles')");
        private readonly Held _group = new Held("placed lamps");
        private bool _small;

        public HaloLight(Shader shader)
        {
            _shader = shader;
        }

        /// <summary>Null without the shader (logged): the game's halos stay the game's.</summary>
        public static HaloLight Create()
        {
            Shader shader = ShaderBundle.Get(ShaderBundle.LightHalo);
            if (shader == null)
            {
                Log.Warn("halos: no halo shader here -- the game's halos are drawn, vehicles' as wide as this mod's headlight range makes them");
                return null;
            }

            return new HaloLight(shader);
        }

        /// <summary>
        /// Every frame the light is Light and Shade's, after the lamps' reach is set (<see cref="LampScale.Reach"/>, <see
        /// cref="VehicleLights.CarReach"/>): what DrawLight's prefix lengthens is what the shader shortens.
        /// </summary>
        public void Hold(bool small)
        {
            _small = small;
            HaloLook look = small ? HaloLook.Small : HaloLook.Game;
            Shader.SetGlobalVector(IdHalo, look.Halo);
            Shader.SetGlobalVector(IdNear, look.Near);
            Shader.SetGlobalVector(IdGlare, look.Glare);
            Shader.SetGlobalVector(IdFlare, look.Flare);
            Shader.SetGlobalVector(IdFlareSize, look.FlareSize);
            Shader.SetGlobalVector(IdSpikes, look.Spikes);
            Shader.SetGlobalVector(IdReach, new Vector4(Math.Max(1f, LampScale.Reach), Math.Max(1f, VehicleLights.CarReach), 0f, 0f));

            LightSystem lights = Singleton<RenderManager>.exists ? Singleton<RenderManager>.instance.lightSystem : null;
            _single.Hold(lights != null ? lights.m_lightMaterialVolume : null, _shader);
            _group.Hold(lights != null ? lights.m_lightMaterialVolumeGroup : null, _shader);
            AnotherModDraws = _single.Others != null && _group.Others != null;
        }

        /// <summary>The game's shader back on its materials.</summary>
        public void GiveBack()
        {
            _single.GiveBack();
            _group.GiveBack();
            AnotherModDraws = false;
        }

        /// <summary>For the detail line.</summary>
        public string Line()
        {
            string look = _small ? "small" : "the game's";
            if (_single.On && _group.On)
                return "halos: Light and Shade's (" + look + ")";
            if (!_single.On && !_group.On)
                return "halos: left to " + (_group.Others ?? _single.Others ?? "the game");
            return "halos: " + look + ", placed lamps' " + (_group.On ? "ours" : "left to " + (_group.Others ?? "the game")) +
                   ", vehicles' " + (_single.On ? "ours" : "left to " + (_single.Others ?? "the game"));
        }

        /// <summary>One of the game's halo materials with our shader on it, and theirs to give back.</summary>
        private sealed class Held
        {
            // The game's shader, kept for a controller that finds ours still on: both have the same name, so Shader.Find could give either.
            private static Shader _game;

            private readonly string _what;
            private Material _material, _left;
            private Shader _theirs, _leftShader;

            public Held(string what)
            {
                _what = what;
            }

            public bool On
            {
                get { return _material != null && _theirs != null; }
            }

            /// <summary>The shader of a material left alone (another mod's), or null.</summary>
            public string Others { get; private set; }

            public void Hold(Material material, Shader ours)
            {
                if (!ReferenceEquals(material, _material))
                {
                    GiveBack();
                    if (material == null)
                        return;

                    Shader found = material.shader;
                    // Looked at once: a shader's name is a new string at every call.
                    if (ReferenceEquals(material, _left) && ReferenceEquals(found, _leftShader))
                        return;

                    if (found != ours && (found == null || found.name != ShaderBundle.LightHalo))
                    {
                        _left = material;
                        _leftShader = found;
                        Others = "'" + (found != null ? found.name : "no shader") + "'";
                        Log.Msg("halos: the " + _what + " left to " + Others + " (another mod's)");
                        return;
                    }

                    if (found != ours)
                        _game = found;
                    if (_game == null)
                        return;

                    _left = null;
                    _leftShader = null;
                    Others = null;
                    _material = material;
                    _theirs = _game;
                }

                // Every frame: another mod may have put the game's shader back on it.
                if (_material != null && _material.shader != ours)
                {
                    _material.shader = ours;
                    Log.Msg("halos: the " + _what + " drawn by Light and Shade's shader");
                }
            }

            public void GiveBack()
            {
                if (_material != null && _theirs != null && _material.shader != _theirs)
                {
                    _material.shader = _theirs;
                    Log.Msg("halos: the " + _what + " given back to the game's shader");
                }

                _material = null;
                _theirs = null;
            }
        }
    }
}
