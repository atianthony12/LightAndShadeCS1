using System;
using System.Collections.Generic;
using ColossalFramework;
using HarmonyLib;
using UnityEngine;

namespace RealLight.Lighting
{
    /// <summary>
    /// Vehicles' lights as Light and Shade draws them (the laws in <see cref="VehicleLamps"/>): each vehicle's
    /// headlight colour, a high beam on a dark clear road, tail lights a glow behind the car, brake lights
    /// that ease. Set by LightController each frame it holds the lamps; off (<see cref="On"/> false) every
    /// vehicle is drawn as the game draws it, as <see cref="LampScale"/> has it. Runs on the render thread,
    /// reading the vehicles as Vehicle.RenderInstance itself does.
    /// </summary>
    public static class VehicleLights
    {
        /// <summary>True while Light and Shade holds the lamps.</summary>
        public static bool On;

        /// <summary>Headlights' range x this (Headlight reach; only while Light and Shade's falloff draws).</summary>
        public static float CarReach = 1f;

        /// <summary>A tail light's strength and a full brake light's (intensity).</summary>
        public static float TailStrength = 1f, BrakeStrength = 1f;

        /// <summary>A tail light's range (m).</summary>
        public static float TailRange = (float)VehicleLamps.TailRange;

        /// <summary>Brake light fade (s): 0 snaps, as the game.</summary>
        public static float BrakeFade;

        /// <summary>A high beam's range = the headlight's x 1 + this; 0 no high beams.</summary>
        public static float HighBeam;

        private const VehicleInfo.VehicleType Road = VehicleInfo.VehicleType.Car | VehicleInfo.VehicleType.Trolleybus;

        private const VehicleInfo.VehicleType Ground = Road | VehicleInfo.VehicleType.Metro | VehicleInfo.VehicleType.Train | VehicleInfo.VehicleType.Tram |
                                                       VehicleInfo.VehicleType.Monorail | VehicleInfo.VehicleType.Bicycle;

        /// <summary>A tail light's red (gamma): deep, as a lens's; the Workshop's (255, 100, 100) is pink.</summary>
        private static readonly Color TailColour = new Color(1f, 40f / 255f, 25f / 255f);

        private const float LowBrake = 0.5f, FullBrake = 5f;
        private const VehicleInfo.VehicleType NoType = VehicleInfo.VehicleType.None;

        // By vehicle id (65536: mods raise the game's 16384): the eased values, when each was last drawn,
        // whether its road is clear for a high beam.
        private static float[] _brake, _beam, _seen;
        private static bool[] _clear;

        // The headlights by slot: their colour (gamma, brightest channel 1) and strength.
        private static readonly Color[] MixColour = new Color[VehicleLamps.Slots];
        private static readonly float[] MixGain = new float[VehicleLamps.Slots];
        private static double _mixWarm = -1.0, _mixLed = -1.0;
        private static bool _mixOn;

        // The vehicle being drawn (Begin), and the light (LampEffect).
        private static ushort _id;
        private static VehicleInfo.VehicleType _type = NoType;
        private static Vector3 _forward;
        private static float _brakeNow, _beamNow;
        private static readonly Dictionary<LightEffect, Effect> Effects = new Dictionary<LightEffect, Effect>();
        private static Effect _effect;

        // For the detail line: lamps drawn since it was last read, and frames.
        private static int _heads, _highs, _tails, _lastFrame, _frames;

        /// <summary>A light on a vehicle: the game's fade, what it is, its intensity as set.</summary>
        internal sealed class Effect
        {
            public string Name;
            public float FadeStart, FadeEnd;
            public float Intensity;
            public bool Siren;
            public bool Logged;
        }

        /// <summary>All back to the game's.</summary>
        public static void Reset()
        {
            On = false;
            CarReach = 1f;
            HighBeam = 0f;
        }

        /// <summary>The headlights' mix: <paramref name="on"/> false the game's own colour on every car.</summary>
        public static void SetMix(bool on, double warm, double led)
        {
            if (on == _mixOn && warm == _mixWarm && led == _mixLed)
                return;
            _mixOn = on;
            _mixWarm = warm;
            _mixLed = led;
            for (int i = 0; i < VehicleLamps.Slots; i++)
            {
                double gain;
                Rgb c = VehicleLamps.Blackbody(VehicleLamps.Kelvin(i, warm, led, out gain));
                double top = Math.Max(c.R, Math.Max(c.G, c.B));
                MixColour[i] = new Color(Mathf.LinearToGammaSpace((float)(c.R / top)), Mathf.LinearToGammaSpace((float)(c.G / top)), Mathf.LinearToGammaSpace((float)(c.B / top)));
                MixGain[i] = (float)(gain * top);
            }
        }

        /// <summary>The effect drawn for a vehicle now: what is known of it, its fade on first sight (the game's).</summary>
        internal static Effect Known(LightEffect light, float fadeStart, float fadeEnd)
        {
            Effect found;
            if (!Effects.TryGetValue(light, out found))
            {
                Light component = light.GetComponent<Light>();
                found = new Effect
                {
                    Name = light.name,
                    FadeStart = fadeStart,
                    FadeEnd = fadeEnd,
                    Intensity = component != null ? component.intensity : 0f,
                    Siren = VehicleLamps.IsSiren(light.m_blinkType != LightEffect.BlinkType.None, light.m_rotationSpeed != 0, light.m_offRange.x,
                                                 component != null ? component.range : 0f),
                };
                Effects.Add(light, found);
                LampScale.CarFadeEnd = Mathf.Max(LampScale.CarFadeEnd, fadeEnd);
            }

            return found;
        }

        internal static bool Find(LightEffect light, out Effect found)
        {
            return Effects.TryGetValue(light, out found);
        }

        /// <summary>The light LightEffect.RenderEffect is drawing for a vehicle; not the one <see cref="Begin"/> saw (a preview): told nothing.</summary>
        internal static void LampEffect(Effect effect, ushort vehicle)
        {
            _effect = effect;
            if (vehicle != _id)
                _type = NoType;
        }

        /// <summary>
        /// A vehicle about to be drawn: its brake light eased (<paramref name="lightState"/>'s y is what
        /// its mesh's lamps show), its high beam looked at.
        /// </summary>
        internal static void Begin(VehicleInfo info, Vector3 position, Quaternion rotation, ref Vector4 lightState, Vector3 velocity, InstanceID id, bool underground)
        {
            ushort vehicle = id.Vehicle;
            _id = vehicle;
            _type = NoType;
            _brakeNow = 0f;
            _beamNow = 0f;
            if (!On || vehicle == 0 || info == null)
                return;
            VehicleInfo.VehicleType type = info.m_vehicleType;
            if ((type & Ground) == NoType)
                return;
            _type = type;
            _forward = rotation * Vector3.forward;
            if ((type & Road) == NoType)
                return;

            if (_seen == null)
            {
                _seen = new float[65536];
                _brake = new float[65536];
                _beam = new float[65536];
                _clear = new bool[65536];
            }

            float now = Time.unscaledTime;
            float seconds = now - _seen[vehicle];
            _seen[vehicle] = now;
            // Not drawn for a while (or the id's a new vehicle): as it stands, no animation from nothing.
            bool fresh = seconds > 1f || seconds < 0f;

            float speed2 = velocity.sqrMagnitude;
            bool braking = lightState.y >= 1f || speed2 < (float)(VehicleLamps.HeldSpeed * VehicleLamps.HeldSpeed);
            float target = braking ? 1f : 0f;
            float brake = fresh || BrakeFade <= 0f
                ? target
                : (float)VehicleLamps.Ease(_brake[vehicle], target, seconds, VehicleLamps.BrakeRise(BrakeFade), VehicleLamps.BrakeFall(BrakeFade));
            _brake[vehicle] = brake;
            _brakeNow = brake;
            lightState.y = LowBrake + (FullBrake - LowBrake) * brake;

            if (HighBeam <= 0f)
                return;
            // A sixteenth of them a frame: a driver's eye, not a sensor.
            if (fresh || ((vehicle + Time.frameCount) & 15) == 0)
                _clear[vehicle] = !underground && speed2 > (float)(VehicleLamps.BeamSpeed * VehicleLamps.BeamSpeed) && RoadClear(vehicle, position, _forward);
            float beam = fresh
                ? (_clear[vehicle] ? 1f : 0f)
                : (float)VehicleLamps.Ease(_beam[vehicle], _clear[vehicle] ? 1.0 : 0.0, seconds, VehicleLamps.BeamEase, VehicleLamps.BeamEase);
            _beam[vehicle] = beam;
            _beamNow = beam;
        }

        /// <summary>No lamp lights the road here or just ahead, and nobody's in the beam, ahead or coming.</summary>
        private static bool RoadClear(ushort self, Vector3 position, Vector3 forward)
        {
            if (Singleton<RenderManager>.instance.lightSystem.DayLightIntensity >= 1f)
                return false;
            if (LitGrid.Lit(position) || LitGrid.Lit(position + forward * (float)VehicleLamps.LitLook))
                return false;

            VehicleManager manager = Singleton<VehicleManager>.instance;
            Vehicle[] vehicles = manager.m_vehicles.m_buffer;
            ushort[] grid = manager.m_vehicleGrid;
            Vector3 far = position + forward * (float)VehicleLamps.BeamLook;
            const int resolution = VehicleManager.VEHICLEGRID_RESOLUTION;
            const float cell = VehicleManager.VEHICLEGRID_CELL_SIZE;
            const float half = resolution * 0.5f;
            float margin = cell;
            int x0 = Mathf.Max((int)((Mathf.Min(position.x, far.x) - margin) / cell + half), 0);
            int x1 = Mathf.Min((int)((Mathf.Max(position.x, far.x) + margin) / cell + half), resolution - 1);
            int z0 = Mathf.Max((int)((Mathf.Min(position.z, far.z) - margin) / cell + half), 0);
            int z1 = Mathf.Min((int)((Mathf.Max(position.z, far.z) + margin) / cell + half), resolution - 1);
            var right = new Vector3(forward.z, 0f, -forward.x);
            const Vehicle.Flags Mask = Vehicle.Flags.Created | Vehicle.Flags.Spawned | Vehicle.Flags.Deleted | Vehicle.Flags.Underground | Vehicle.Flags.Flying;
            const Vehicle.Flags Wanted = Vehicle.Flags.Created | Vehicle.Flags.Spawned;

            for (int z = z0; z <= z1; z++)
            {
                for (int x = x0; x <= x1; x++)
                {
                    ushort other = grid[z * resolution + x];
                    int guard = 0;
                    while (other != 0 && guard++ < 4096)
                    {
                        ref Vehicle v = ref vehicles[other];
                        if (other != self && (v.m_flags & Mask) == Wanted)
                        {
                            Vector3 d = v.GetLastFramePosition() - position;
                            if (VehicleLamps.InBeam(Vector3.Dot(d, forward), Vector3.Dot(d, right), d.y))
                                return false;
                        }

                        other = v.m_nextGridVehicle;
                    }
                }
            }

            return true;
        }

        /// <summary>A vehicle's light going to LightSystem.DrawLight: what Light and Shade makes of it.</summary>
        internal static void Apply(ref LightType type, ref Vector3 dir, ref Color color, ref float intensity, ref float range, ref float spotAngle, ref float spotLeaking)
        {
            if (!On)
            {
                intensity *= LampScale.Car;
                return;
            }

            bool marked = LampScale.MarkVehicles;
            bool ground = _type != NoType;
            bool spot = type == LightType.Spot;
            float facing = ground ? Vector3.Dot(dir, _forward) : 0f;
            Effect effect = _effect;
            VehicleLightKind kind = VehicleLamps.Classify(color.r, color.g, color.b, spot, effect != null && effect.Siren, facing, ground);
            if (effect != null && !effect.Logged)
            {
                effect.Logged = true;
                Log.Detail("vehicle lights: '" + effect.Name + "' (" + type + ", " + spotAngle.ToString("F0") + " degrees, range " + range.ToString("F1") + " m) drawn as " + kind);
            }

            Count(kind);
            switch (kind)
            {
                case VehicleLightKind.Tail:
                {
                    // Whichever of the Workshop's two effects the car's speed picked, or a vehicle's own:
                    // one lamp, a deep red cone back and a little down, its fade and daylight as they came.
                    float shown = effect != null && effect.Intensity > 0f ? Mathf.Clamp01(intensity / effect.Intensity) : 1f;
                    type = LightType.Spot;
                    dir = (-_forward + Vector3.down * (float)VehicleLamps.TailDown).normalized;
                    color = TailColour;
                    intensity = shown * (float)VehicleLamps.TailStrength(TailStrength, BrakeStrength, _brakeNow);
                    range = TailRange;
                    spotAngle = (float)VehicleLamps.TailAngle;
                    spotLeaking = LampScale.MarkVehicles ? LampScale.TailMark : 0f;
                    return;
                }

                case VehicleLightKind.Head:
                {
                    intensity *= LampScale.Car;
                    if (_mixOn && (_type & Road) != NoType)
                    {
                        int slot = VehicleLamps.Slot(_id);
                        color = MixColour[slot];
                        intensity *= MixGain[slot];
                    }

                    range *= CarReach * (1f + HighBeam * _beamNow);
                    if (_beamNow > 0f)
                    {
                        dir = (dir + Vector3.up * ((float)VehicleLamps.BeamLift * _beamNow)).normalized;
                        if (_beamNow > 0.5f)
                            _highs++;
                    }

                    if (marked)
                        spotLeaking = LampScale.Marked(spotLeaking, (_type & Road) != NoType);
                    return;
                }

                case VehicleLightKind.Siren:
                    // Its range with the others' (the shader takes one reach for all vehicles, its falloff the game's range's).
                    intensity *= (float)VehicleLamps.SirenScale(LampScale.Car, Singleton<RenderManager>.instance.lightSystem.DayLightIntensity);
                    range *= CarReach;
                    if (marked)
                        spotLeaking = LampScale.Marked(spotLeaking, false);
                    return;

                default:
                    intensity *= LampScale.Car;
                    range *= CarReach;
                    if (marked)
                        spotLeaking = LampScale.Marked(spotLeaking, false);
                    return;
            }
        }

        private static void Count(VehicleLightKind kind)
        {
            int frame = Time.frameCount;
            if (frame != _lastFrame)
            {
                _lastFrame = frame;
                _frames++;
            }

            if (kind == VehicleLightKind.Head)
                _heads++;
            else if (kind == VehicleLightKind.Tail)
                _tails++;
        }

        /// <summary>For the detail line (its counts then start again).</summary>
        public static string Line()
        {
            int frames = Math.Max(_frames, 1);
            string text = "vehicle lights a frame: " + (_heads / frames) + " head (" + (_highs / frames) + " on high beam), " + (_tails / frames) + " tail, " + Effects.Count + " kinds seen; " +
                          LitGrid.Count + " cells of road lit" + (VehicleMotion.Wanted ? "; " + VehicleMotion.Count + " moving now, their motion given to FSR" : "");
            _heads = _highs = _tails = _frames = 0;
            return text;
        }

        /// <summary>
        /// A city's gone: nothing kept of its vehicles or lamps. <see cref="Effects"/> stays: an effect
        /// that outlives the city (Vehicle Effects keeps its own) is left with our fade on it, which
        /// read as the game's next time would grow with every load.
        /// </summary>
        public static void Forget()
        {
            _effect = null;
            _seen = null;
            _brake = null;
            _beam = null;
            _clear = null;
            VehicleBoxes.Forget();
            LitGrid.Clear();
        }
    }

    /// <summary>
    /// Where placed lamps light the ground, in the vehicle grid's 32 m cells: a car's high beam stays off
    /// there. Filled as the areas' lamps are baked (<see cref="LightGroupPatch"/>); a removed lamp's cells
    /// stay lit until the next city, which costs a few cars their high beam for a while.
    /// </summary>
    internal static class LitGrid
    {
        private const int Resolution = VehicleManager.VEHICLEGRID_RESOLUTION;
        private const float Cell = VehicleManager.VEHICLEGRID_CELL_SIZE;
        private static readonly bool[] Cells = new bool[Resolution * Resolution];

        public static int Count { get; private set; }

        public static void Add(Vector3 position, float range)
        {
            float half = Resolution * 0.5f;
            int reach = Mathf.CeilToInt(range / Cell);
            int cx = (int)(position.x / Cell + half), cz = (int)(position.z / Cell + half);
            for (int z = Mathf.Max(cz - reach, 0); z <= Mathf.Min(cz + reach, Resolution - 1); z++)
            {
                for (int x = Mathf.Max(cx - reach, 0); x <= Mathf.Min(cx + reach, Resolution - 1); x++)
                {
                    int dx = x - cx, dz = z - cz;
                    if ((dx * dx + dz * dz) * Cell * Cell > (range + Cell) * (range + Cell))
                        continue;
                    if (!Cells[z * Resolution + x])
                    {
                        Cells[z * Resolution + x] = true;
                        Count++;
                    }
                }
            }
        }

        public static bool Lit(Vector3 position)
        {
            float half = Resolution * 0.5f;
            int x = (int)(position.x / Cell + half), z = (int)(position.z / Cell + half);
            return x >= 0 && z >= 0 && x < Resolution && z < Resolution && Cells[z * Resolution + x];
        }

        public static void Clear()
        {
            Array.Clear(Cells, 0, Cells.Length);
            Count = 0;
        }
    }

    /// <summary>Each kind of vehicle's box for <see cref="VehicleMotion"/>: its meshes' bounds, off the road under it.</summary>
    internal static class VehicleBoxes
    {
        // The road must stay outside the box: from this high over the wheels' foot. The sides a little wide: the body sways.
        private const float Foot = 0.08f, Margin = 0.1f;

        private static readonly Dictionary<VehicleInfo, Bounds> Boxes = new Dictionary<VehicleInfo, Bounds>();

        public static void Add(VehicleInfo info, Vector3 position, Quaternion rotation, ushort id)
        {
            Bounds box;
            if (!Boxes.TryGetValue(info, out box))
                Boxes[info] = box = Of(info);
            VehicleMotion.Add(Time.frameCount, id, position, rotation, box.center, box.extents);
        }

        private static Bounds Of(VehicleInfo info)
        {
            Vector3 size = info.m_generatedInfo != null ? info.m_generatedInfo.m_size : new Vector3(2f, 2f, 5f);
            var box = new Bounds(new Vector3(0f, size.y * 0.5f, 0f), size);
            if (info.m_mesh != null)
                box.Encapsulate(info.m_mesh.bounds);
            if (info.m_subMeshes != null)
            {
                foreach (VehicleInfo.MeshInfo part in info.m_subMeshes)
                {
                    var sub = part != null ? part.m_subInfo as VehicleInfoSub : null;
                    if (sub != null && sub.m_mesh != null)
                        box.Encapsulate(sub.m_mesh.bounds);
                }
            }

            box.Expand(Margin * 2f);
            // Not a ship's hull or a hanging cabin, which reach well under their own zero.
            if (box.min.y > -1f)
                box.min = new Vector3(box.min.x, Foot, box.min.z);
            return box;
        }

        public static void Forget()
        {
            Boxes.Clear();
            VehicleMotion.Forget();
        }
    }

    /// <summary>
    /// Vehicle.RenderInstance (the 16-argument one every vehicle goes through, its lights and its LOD): the
    /// brake state its meshes show eased, what <see cref="VehicleLights.Apply"/> needs noted.
    /// </summary>
    [HarmonyPatch(typeof(Vehicle), "RenderInstance", new[]
    {
        typeof(RenderManager.CameraInfo), typeof(VehicleInfo), typeof(Vector3), typeof(Quaternion), typeof(Vector3), typeof(Vector4), typeof(Vector4), typeof(Vector3),
        typeof(float), typeof(Color), typeof(Vehicle.Flags), typeof(Vehicle.Flags2), typeof(int), typeof(InstanceID), typeof(bool), typeof(bool),
    })]
    internal static class VehicleLightsPatch
    {
        private static void Prefix(VehicleInfo info, Vector3 position, Quaternion rotation, ref Vector4 lightState, Vector3 velocity, InstanceID id, bool underground)
        {
            VehicleLights.Begin(info, position, rotation, ref lightState, velocity, id, underground);
            if (VehicleMotion.Wanted && !underground && info != null)
                VehicleBoxes.Add(info, position, rotation, id.Vehicle);
        }
    }
}
