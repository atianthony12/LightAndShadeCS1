using System;
using ColossalFramework;
using UnityEngine;

namespace RealLight.Lighting
{
    /// <summary>
    /// The game's lamps drawn by RealLight/Lamps (<see cref="Lamps"/>): its shader on LightSystem's
    /// own materials -- the same draws, the same inputs; the game's shader back when not wanted. Two:
    /// m_lightMaterial (made from RenderProperties.m_lightShader = Custom/Lights/Group with
    /// MULTI_INSTANCE, drawn by the game's own command buffer at AfterLighting with the lamps' arrays
    /// in its property block: lamps drawn one by one, vehicles', a lamp being moved) and the render
    /// groups' light layer (RenderManager.m_groupLayerMaterials[LightSystem.m_lightLayer], the same
    /// shader without the keyword, into the same buffer: every placed lamp batched into its area's
    /// mesh, LightEffect.m_batchedLight). The floating layer (lamps on water,
    /// Custom/Lights/FloatingGroup: on the water's height) stays the game's. The materials are the
    /// game's and may be made again (a new RenderProperties): looked at every frame they are held.
    /// </summary>
    public sealed class LampLight
    {
        private static readonly int IdLamps = Shader.PropertyToID("_RLLamps");
        private static readonly int IdGain = Shader.PropertyToID("_RLLampGain");
        private static readonly int IdReach = Shader.PropertyToID("_RLLampReach");
        private static readonly int IdCarReach = Shader.PropertyToID("_RLLampCarReach");
        private static readonly int IdBeam = Shader.PropertyToID("_RLLampBeam");
        private static readonly int IdShadow = Shader.PropertyToID("_RLLampShadow");
        private static readonly int IdWide = Shader.PropertyToID("_RLLampWide");
        private static readonly int IdWideMore = Shader.PropertyToID("_RLLampWideMore");
        private static readonly int IdHead = Shader.PropertyToID("_RLLampHead");
        private static readonly int IdSpill = Shader.PropertyToID("_RLLampSpill");

        /// <summary>The group layer's shader we stand in for (any other left as it is).</summary>
        private const string GroupShader = "Custom/Lights/Group";

        private readonly Shader _shader;
        private readonly double _gain = Lamps.Gain(Lamps.Source);
        private readonly Held _single = new Held("lamps drawn one by one");
        private readonly Held _group = new Held("placed lamps (batched by area)");

        private LampLight(Shader shader)
        {
            _shader = shader;
        }

        /// <summary>Null without the shader (logged): the game's lamps stay the game's.</summary>
        public static LampLight Create()
        {
            Shader shader = ShaderBundle.Get("RealLight/Lamps");
            if (shader == null || !shader.isSupported)
            {
                Log.Warn("lamps: RealLight/Lamps " + (shader == null ? "not in the bundle" : "not supported here") + " -- the game's lamps are drawn as they are");
                return null;
            }

            return new LampLight(shader);
        }

        /// <summary>
        /// Light and Shade's lamps (or the game's falloff with the colour alone, <paramref name="fade"/> false);
        /// <paramref name="colour"/> 1 the game's colours, 0 white; <paramref name="reach"/> the range drawn
        /// over the game's (LampScale.Reach, which DrawLight's prefix applies; the groups' shader draws it
        /// over their baked range): the falloff stays the game's range's, its window moved out;
        /// <paramref name="carReach"/> the same for vehicles' lights (VehicleLights.CarReach);
        /// <paramref name="edge"/> the spots' beam (Spot edge, Lamps.Cone), 0 the game's;
        /// <paramref name="shadows"/> narrow spots' shadows from the depth buffer (Lamps.ShadowMostAngle);
        /// <paramref name="spill"/> the share of narrow spots' leak kept outside their beam (Lamps.Spill), 1 the game's.
        /// <paramref name="wide"/> the shadow every other lamp but vehicles' casts (Shadows from every street lamp; only with
        /// <paramref name="shadows"/>), 0 none; <paramref name="turn"/> its walk's start turned by the frame (Light and Shade's TAA attached).
        /// <paramref name="nightUp"/> / <paramref name="nightSide"/> / <paramref name="nightDown"/>: the night's shade (luminance; LightFrame.Up / Side / Down) its walk is
        /// culled against (Lamps.WideCullFrom), 0 none.
        /// <paramref name="head"/> the shadow a vehicle's headlight casts (Headlight shadows, 2026-12-02; only with <paramref name="shadows"/>):
        /// the same walk, its fade and cull, stopped Lamps.HeadStop short of the lamp, its casters Lamps.HeadFace ahead of it; 0 none.
        /// </summary>
        public void Hold(bool fade, double colour, double brightness, double reach, double carReach, double edge, bool shadows, double spill, double wide, double head, bool turn,
                         double nightUp = 0.0, double nightSide = 0.0, double nightDown = 0.0)
        {
            Material single, group;
            GameMaterials(out single, out group);
            _single.Hold(single, _shader, _gain);
            _group.Hold(group, _shader, _gain);
            if (!_single.On && !_group.On)
                return;

            Shader.SetGlobalVector(IdLamps, new Vector4(fade ? 1f : 0f, (float)Lamps.Source, (float)_gain, (float)Math.Max(0.0, Math.Min(1.0, colour))));
            Shader.SetGlobalFloat(IdGain, (float)Math.Max(0.0, brightness));
            double k = Math.Max(1.0, reach);
            Shader.SetGlobalFloat(IdReach, (float)(k * k));
            double car = Math.Max(1.0, carReach);
            Shader.SetGlobalFloat(IdCarReach, (float)(car * car));
            Shader.SetGlobalFloat(IdBeam, (float)Math.Max(0.0, Math.Min(1.0, edge)));
            Shader.SetGlobalVector(IdShadow, new Vector4(shadows ? 1f : 0f, (float)Math.Cos(Lamps.ShadowMostAngle * Math.PI / 180.0), Lamps.ShadowSteps, (float)Lamps.LeafExtinction));
            Shader.SetGlobalFloat(IdSpill, (float)(1.0 - Math.Max(0.0, Math.Min(1.0, spill))));
            Shader.SetGlobalVector(IdWide, new Vector4(shadows ? (float)Math.Max(0.0, Math.Min(1.0, wide)) : 0f, turn ? 1f : 0f, Lamps.WideSteps, (float)Lamps.WideEdge));
            Shader.SetGlobalVector(IdWideMore, new Vector4((float)Math.Max(0.0, nightUp), (float)Math.Max(0.0, nightSide), (float)Math.Max(0.0, nightDown), (float)(LampDepth.Drawn ? Lamps.MapSoft : Lamps.WideSoft)));
            // Headlights' shadow (2026-12-02): x its strength (0 none: today's picture), y the stop, z the caster's least distance ahead
            // of the lamp along its beam, w the penumbra's disc (turned only while the TAA averages, as the street lamps': _RLLampWide.y).
            double headShown = shadows ? Math.Max(0.0, Math.Min(1.0, head)) : 0.0;
            Shader.SetGlobalVector(IdHead, new Vector4((float)headShown, (float)Lamps.HeadStop, (float)Lamps.HeadFace, (float)Lamps.HeadSoft));
            if (headShown != _headLogged)
            {
                _headLogged = headShown;
                Log.Msg("lamps: headlight shadows " + (headShown > 0.0
                    ? "at " + (headShown * 100).ToString("F0") + "% (the street lamps' walk, stopped " + Lamps.HeadStop.ToString("F1") + " m short of the lamp, casters " +
                      Lamps.HeadFace.ToString("F1") + " m ahead of it along the beam, a " + Lamps.HeadSoft.ToString("F2") + " m disc under the TAA)"
                    : "off" + (head > 0.0 && !shadows ? " (Lamp shadows off)" : "")));
            }
        }

        // The headlights' shadow last logged (-1: not yet).
        private double _headLogged = -1.0;

        /// <summary>True while RealLight/Lamps draws any of the game's lamps.</summary>
        public bool Any
        {
            get { return _single.On || _group.On; }
        }

        /// <summary>True while RealLight/Lamps is on the material of the lamps drawn one by one (vehicles' among them).</summary>
        public bool OneByOne
        {
            get { return _single.On; }
        }

        /// <summary>The game's shaders back on its materials.</summary>
        public void GiveBack()
        {
            _single.GiveBack();
            _group.GiveBack();
        }

        private static void GameMaterials(out Material single, out Material group)
        {
            single = null;
            group = null;
            if (!Singleton<RenderManager>.exists)
                return;
            RenderManager render = Singleton<RenderManager>.instance;
            LightSystem lights = render.lightSystem;
            if (lights == null)
                return;
            single = lights.m_lightMaterial;
            Material[] layers = render.m_groupLayerMaterials;
            int layer = lights.m_lightLayer;
            if (layers != null && layer >= 0 && layer < layers.Length)
                group = layers[layer];
        }

        /// <summary>For the detail line.</summary>
        public string Line(bool fade, double colour, double brightness, double edge, bool shadows, double spill, double wide, double head, double style)
        {
            string cars = ", headlights x" + LampScale.Car.ToString("F2") + " reach x" + VehicleLights.CarReach.ToString("F2") +
                          ", tail " + VehicleLights.TailStrength.ToString("F2") + " brake " + VehicleLights.BrakeStrength.ToString("F2") + " to " + VehicleLights.TailRange.ToString("F1") +
                          " m, high beam range x" + (1f + VehicleLights.HighBeam).ToString("F2") + ", seen to x" + LampScale.CarDistance.ToString("F2") +
                          (LampScale.CarFadeEnd > 0f ? " of their fade (the farthest the game's " + LampScale.CarFadeEnd.ToString("F0") + " m)" : " of their fade") +
                          "; " + VehicleLights.Line();
            if (!_single.On && !_group.On)
                return "lamps: the game's" + cars;
            string which = _single.On && _group.On ? "" : (_single.On ? ", placed lamps the game's" : ", lamps drawn one by one the game's");
            return "lamps: Light and Shade's (" + (fade ? "inverse square x" + _gain.ToString("F1") + ", reach x" + LampScale.Reach.ToString("F2") : "the game's falloff") +
                   ", colour " + (colour * 100).ToString("F0") + "%, brightness " + (brightness * 100).ToString("F0") + "%, spot edge " +
                   (edge * 100).ToString("F0") + "% (a 30-degree spot full to " + (Math.Acos(Lamps.InnerCos(Math.Cos(Math.PI / 6.0), edge)) * 180.0 / Math.PI).ToString("F1") +
                   " degrees, its centre x" + Lamps.BeamGain(Math.Cos(Math.PI / 6.0), Lamps.InnerCos(Math.Cos(Math.PI / 6.0), edge)).ToString("F2") + "), spot shadows " +
                   (shadows ? "on (spots up to " + Lamps.ShadowMostAngle.ToString("F0") + " degrees, " + Lamps.ShadowSteps + " steps; trees' own pixels from every lamp, leaves taking " +
                                Lamps.LeafExtinction.ToString("F2") + " a metre" +
                                (wide > 0.0 ? "; every other lamp but vehicles' at " + (Math.Min(1.0, wide) * 100).ToString("F0") + "%, " + (LampDepth.Drawn ? "by the depth's blocks" : Lamps.WideSteps + " steps") + ", faded under " + Lamps.WideFadeFull.ToString("F1") + " px a metre at the lamp on a " + Lamps.WideLines.ToString("F0") +
                                             "-line screen and where the lamp adds under " + (Lamps.WideCullFull * 100).ToString("F0") + "% of the night's shade (none walked under " +
                                             (Lamps.WideCullFrom * 100).ToString("F0") + "%, or a shadow under " + (Lamps.WideWorth * 100).ToString("F0") + "% of itself), its penumbra a " + (LampDepth.Drawn ? Lamps.MapSoft.ToString("F2") + " m disc, worked out" : Lamps.WideSoft.ToString("F2") + " m disc under the TAA") : "") +
                                (head > 0.0 ? "; headlights at " + (Math.Min(1.0, head) * 100).ToString("F0") + "% (stop " + Lamps.HeadStop.ToString("F1") + " m, casters " +
                                              Lamps.HeadFace.ToString("F1") + " m ahead of the lamp)" : "") + ")" : "off") +
                   ", spill " + (spill * 100).ToString("F0") + "% of their leak outside the beam, light style " +
                   (style > 0.0 && fade ? "Cinematic's x" + style.ToString("F2") + ": narrow spots wash walls, their reach x" + (1.0 + Lamps.WashReach * style).ToString("F1") : "off") + cars + which + ")";
        }

        /// <summary>One of the game's lamp materials with our shader on it, and theirs to give back.</summary>
        private sealed class Held
        {
            private readonly string _what;
            private Material _material;
            private Shader _theirs;
            private bool _logged, _skipLogged;

            public Held(string what)
            {
                _what = what;
            }

            /// <summary>True while our shader is on the game's material.</summary>
            public bool On
            {
                get { return _material != null && _theirs != null; }
            }

            public void Hold(Material material, Shader ours, double gain)
            {
                if (material != _material)
                {
                    GiveBack();
                    if (material == null)
                        return;
                    // The group layer only when it is the shader decoded (a mod's own, or the floating
                    // one's on the water height, would be drawn wrong).
                    Shader found = material.shader;
                    if (found != ours && (found == null || found.name != GroupShader))
                    {
                        if (!_skipLogged)
                        {
                            _skipLogged = true;
                            Log.Msg("lamps: " + _what + " left to '" + (found != null ? found.name : "none") + "' (not " + GroupShader + ")");
                        }
                        return;
                    }

                    _material = material;
                    // Ours already on it (a controller before this one): the game's found by name.
                    _theirs = found == ours ? Shader.Find(GroupShader) : found;
                }

                if (_material == null)
                    return;
                if (_material.shader != ours)
                {
                    _material.shader = ours;
                    if (!_logged)
                    {
                        _logged = true;
                        Log.Msg("lamps: the game's " + _what + " drawn by RealLight/Lamps in place of '" + (_theirs != null ? _theirs.name : "none") +
                                "' -- the inverse square of a lamp " + (Lamps.Source * 100).ToString("F0") + "% of its range across, x" +
                                gain.ToString("F1") + " (the game's light inside its reach kept)");
                    }
                }
            }

            public void GiveBack()
            {
                if (_material != null && _theirs != null && _material.shader != _theirs)
                {
                    _material.shader = _theirs;
                    Log.Msg("lamps: the game's " + _what + " given back to '" + _theirs.name + "'");
                    _logged = false;
                }

                _material = null;
                _theirs = null;
            }
        }
    }
}
