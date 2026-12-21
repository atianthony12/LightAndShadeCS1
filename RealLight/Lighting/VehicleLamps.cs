using System;

namespace RealLight.Lighting
{
    /// <summary>What a vehicle's light is, from its colour and where it points (<see cref="VehicleLamps.Classify"/>).</summary>
    public enum VehicleLightKind
    {
        /// <summary>Chassis lights, an aircraft's: scaled as they always were.</summary>
        Other,
        Head,
        Tail,

        /// <summary>A siren or a beacon (<see cref="VehicleLamps.IsSiren"/>): its own colour and aim, the game's strength by day (<see cref="VehicleLamps.SirenScale"/>).</summary>
        Siren,
    }

    /// <summary>
    /// The laws of vehicles' lights (<see cref="VehicleLights"/> applies them on the render thread). Pure.
    /// </summary>
    /// <remarks>
    /// WHAT THE GAME HAS (assets and IL, 2026-11-05): headlights are LightEffects on the vehicle ("Small
    /// Car Light Left": a spot 40 degrees across, range 15, intensity 5, colour (1, 1, 0.97)), every car's
    /// the same. It has NO tail lights as lights: those on the author's cars come from the Workshop's
    /// Tail Lights Mod for Vanilla Vehicles, through Vehicle Effects: two effects cloned from "Flood Light
    /// Red" -- Tail_Light_Asset (range 7, leak 0.5) above 25 and Brake_Light_Asset (range 10, leak 1) below
    /// it, chosen by SPEED, not braking, both of type Area, which LightEffect.RenderEffect draws as a light
    /// all round. Hence a flood. Told apart by colour and direction here, not by name, so any vehicle
    /// asset's own tail lights count.
    /// THE BRAKES (CarAI.SimulationStep): Frame.m_lightIntensity.y is 5 while the car's acceleration is
    /// under -0.1, else 0.5; Vehicle.RenderInstance passes the nearest frame's as lightState, a step.
    /// </remarks>
    public static class VehicleLamps
    {
        /// <summary>A halogen headlight: its colour temperature and how far cars' differ from it (K).</summary>
        public const double HalogenKelvin = 3400.0, HalogenSpread = 200.0;

        /// <summary>A xenon headlight, and the cars neither warm nor LED.</summary>
        public const double XenonKelvin = 4500.0, XenonSpread = 300.0;

        /// <summary>An LED headlight.</summary>
        public const double LedKelvin = 6500.0, LedSpread = 500.0;

        /// <summary>Each kind's light against a xenon's: a halogen is dimmer, an LED brighter.</summary>
        public const double HalogenGain = 0.85, LedGain = 1.15;

        /// <summary>How many different headlights there are; each vehicle has one by its id (<see cref="Slot"/>).</summary>
        public const int Slots = 64;

        /// <summary>A tail light's range at a Tail light reach of 100% (m): a glow behind the car, not a flood.</summary>
        public const double TailRange = 5.0;

        /// <summary>A tail light's whole cone (degrees), and how far down it points (the down part of its direction).</summary>
        public const double TailAngle = 110.0, TailDown = 0.2;

        /// <summary>How much a high beam lifts the headlight's aim: the game's dips 0.09, so to level.</summary>
        public const double BeamLift = 0.09;

        /// <summary>How far a driver looks ahead for traffic before a high beam (m).</summary>
        public const double BeamLook = 150.0;

        /// <summary>The road this far ahead (m) is looked at too: a lit stretch coming up takes the high beam off.</summary>
        public const double LitLook = 40.0;

        /// <summary>A placed lamp of this range (m) lights the road: smaller ones are porch and sign lights.</summary>
        public const double LitRange = 12.0;

        /// <summary>
        /// Slower than this no high beam: crawling. In Vehicle.RenderInstance's velocity (the frame's x
        /// 3.75, IL), where a 100 km/h road is about 60, so about 30 km/h.
        /// </summary>
        public const double BeamSpeed = 18.0;

        /// <summary>Slower than this a car stands on its brake: the game's own light is only for slowing down.</summary>
        public const double HeldSpeed = 0.3;

        /// <summary>A high beam comes on and goes off over about three times this (s).</summary>
        public const double BeamEase = 0.05;

        /// <summary>A vehicle's slot among <see cref="Slots"/>, by its id (Fibonacci hashing: neighbouring ids spread).</summary>
        public static int Slot(uint id)
        {
            return (int)((id * 2654435761u) >> 26);
        }

        /// <summary>
        /// The colour temperature of a slot's headlight. <paramref name="warm"/> and <paramref name="led"/>
        /// are the shares of halogen and LED cars (scaled down together past 100%), the rest xenon; a slot's
        /// place inside its share sets its colour within the kind's spread.
        /// </summary>
        public static double Kelvin(int slot, double warm, double led, out double gain)
        {
            warm = Math.Max(0.0, warm);
            led = Math.Max(0.0, led);
            double sum = warm + led;
            if (sum > 1.0)
            {
                warm /= sum;
                led /= sum;
            }

            double p = (slot + 0.5) / Slots;
            if (p < warm)
            {
                gain = HalogenGain;
                return HalogenKelvin + HalogenSpread * (2.0 * p / warm - 1.0);
            }

            double xenon = 1.0 - warm - led;
            if (p < warm + xenon)
            {
                gain = 1.0;
                return XenonKelvin + XenonSpread * (2.0 * (p - warm) / xenon - 1.0);
            }

            gain = LedGain;
            return LedKelvin + LedSpread * (2.0 * (p - warm - xenon) / Math.Max(led, 1e-6) - 1.0);
        }

        /// <summary>
        /// A black body's colour as linear sRGB at luminance 1 (the chromaticity by the cubic fits of the
        /// Planckian locus, Kang et al. 2002, 1667-25000 K), negative channels clipped.
        /// </summary>
        public static Rgb Blackbody(double kelvin)
        {
            double t = Math.Max(1667.0, Math.Min(25000.0, kelvin));
            double i = 1000.0 / t;
            double x = t < 4000.0
                ? -0.2661239 * i * i * i - 0.2343589 * i * i + 0.8776956 * i + 0.179910
                : -3.0258469 * i * i * i + 2.1070379 * i * i + 0.2226347 * i + 0.240390;
            double y;
            if (t < 2222.0)
                y = -1.1063814 * x * x * x - 1.34811020 * x * x + 2.18555832 * x - 0.20219683;
            else if (t < 4000.0)
                y = -0.9549476 * x * x * x - 1.37418593 * x * x + 2.09137015 * x - 0.16748867;
            else
                y = 3.0817580 * x * x * x - 5.87338670 * x * x + 3.75112997 * x - 0.37001483;

            double bigX = x / y, bigZ = (1.0 - x - y) / y;
            var c = new Rgb(
                Math.Max(0.0, 3.2406 * bigX - 1.5372 - 0.4986 * bigZ),
                Math.Max(0.0, -0.9689 * bigX + 1.8758 + 0.0415 * bigZ),
                Math.Max(0.0, 0.0557 * bigX - 0.2040 + 1.0570 * bigZ));
            double l = c.Luminance;
            return new Rgb(c.R / l, c.G / l, c.B / l);
        }

        /// <summary>
        /// A vehicle's light by what it looks like. <paramref name="facing"/>: its direction along the
        /// vehicle's forward (1 straight ahead; meaningless without <paramref name="spot"/>, a light that
        /// has none). <paramref name="ground"/>: the vehicle runs on the ground (an aircraft's red
        /// navigation light is no tail light). <paramref name="siren"/>: <see cref="IsSiren"/>.
        /// </summary>
        public static VehicleLightKind Classify(double r, double g, double b, bool spot, bool siren, double facing, bool ground)
        {
            if (!ground)
                return VehicleLightKind.Other;
            if (siren)
                return VehicleLightKind.Siren;
            if (r >= 0.4 && g < 0.6 * r && b < 0.6 * r && (!spot || facing < 0.3))
                return VehicleLightKind.Tail;
            double top = Math.Max(r, Math.Max(g, b)), low = Math.Min(r, Math.Min(g, b));
            if (spot && facing > 0.5 && low >= 0.6 * top)
                return VehicleLightKind.Head;
            return VehicleLightKind.Other;
        }

        /// <summary>
        /// A siren or a beacon: it blinks, it turns, or -- the game's own, which do neither (read from its assets 2026-12-20:
        /// police, ambulance and fire engine lights are plain spots, 20 m, taken in turns by a MultiEffect) -- it never goes
        /// off by day (<paramref name="offFrom"/>, LightEffect.m_offRange.x: 1000; a headlight's 0.1, the Workshop's tail
        /// lights' 0.6) and reaches farther than a tail light does (the Workshop's 7 and 10 m). Until then the red half of a
        /// police car's and an ambulance's was taken for a tail light.
        /// </summary>
        public static bool IsSiren(bool blinks, bool turns, double offFrom, double range)
        {
            return blinks || turns || (offFrom > 1.0 && range >= SirenRange);
        }

        /// <summary>A light on all day reaching this far (m) is a siren's, not a tail light's.</summary>
        public const double SirenRange = 15.0;

        /// <summary>
        /// A siren's strength x the game's: the game's own in full daylight, the other vehicle lights' (<paramref name="car"/>,
        /// the Headlight brightness row) at night, when every lamp is that much stronger. <paramref name="day"/>: the
        /// game's LightSystem.DayLightIntensity.
        /// </summary>
        public static double SirenScale(double car, double day)
        {
            return 1.0 + (car - 1.0) * (1.0 - Math.Max(0.0, Math.Min(1.0, day)));
        }

        /// <summary>A value after <paramref name="seconds"/> easing to its target; rise and fall are time constants (s).</summary>
        public static double Ease(double value, double target, double seconds, double rise, double fall)
        {
            double tau = target > value ? rise : fall;
            return tau <= 0.0 ? target : target + (value - target) * Math.Exp(-Math.Max(0.0, seconds) / tau);
        }

        /// <summary>The time constant of a brake light coming on: 95% of the way in <paramref name="fade"/> seconds.</summary>
        public static double BrakeRise(double fade)
        {
            return fade / 3.0;
        }

        /// <summary>Going off, half as fast again: a lamp cools slower than it heats.</summary>
        public static double BrakeFall(double fade)
        {
            return fade / 2.0;
        }

        /// <summary>
        /// A vehicle at this place from a driver (<paramref name="along"/> ahead, <paramref name="side"/> to
        /// the side, <paramref name="up"/> above, in m) is one a high beam would dazzle: in a cone 5 m to
        /// each side at the bumper, 23 m at the look's end; a bridge overhead is not.
        /// </summary>
        public static bool InBeam(float along, float side, float up)
        {
            return along > 1f && along < (float)BeamLook && Math.Abs(up) < 10f && Math.Abs(side) < 5f + 0.12f * along;
        }

        /// <summary>A tail light's strength at <paramref name="brake"/> 0..1, between the two rows.</summary>
        public static double TailStrength(double tail, double brakeLight, double brake)
        {
            return tail + (brakeLight - tail) * Math.Max(0.0, Math.Min(1.0, brake));
        }
    }
}
