using System;

namespace RealLight.Lighting
{
    /// <summary>
    /// The sky below the horizon and the map's edge fading into it (the author, 2026-10-03, after the
    /// endless sea: "i think the only viable solution is to extend the sky shader to way below the
    /// map ... having a cubemap usually hides the horizon. my issue is i don't want a cubemap").
    /// Pure: the shader (RealLight/Horizon) does the same per pixel, the CPU gives it its constants
    /// and checks the numbers (tools\test-light.ps1, tools\test-horizon-shader.ps1).
    /// </summary>
    /// <remarks>
    /// - WHERE: the pixels the game left empty below the horizon (the depth at the far plane) --
    ///   which the game's fog band paints in its own colour (Volumetric Weather pins the band to
    ///   0.001 m: every one of them, fully) -- and, over everything drawn, the map's last
    ///   <see cref="Params.EdgeFade"/> metres before its edge (the map's square, 17.28 km), faded
    ///   into the same colour along the same ray: the edge and what lies past it cannot meet in a
    ///   line. The game's edge fog (its last ~1 km, toward its own fog colour, not the real sky) is
    ///   held off while this is drawn.
    /// - TWO LOOKS (the author: "let's try both, haze and the sky continuing down"):
    ///   <see cref="Look.Haze"/>, a ground under the air as UE's sky atmosphere draws its planet:
    ///   the round Earth's ground (radius 6371 km, at the sea's level) seen through the Air's
    ///   closed-form haze from the camera's height, toward the horizon sky's colour in that azimuth
    ///   -- past the true horizon (the dip, <see cref="DipSin"/>) the horizon's colour itself; the
    ///   ground grey (the Light tab's ground albedo) lit by the sun on the level and the shade's light
    ///   from above. <see cref="Look.Sky"/>: the sky carried on downward, as if the world were a
    ///   sphere of sky -- at depression e the sky's colour at elevation e, the sun's glow where the
    ///   sun is (not mirrored).
    /// - Both are continuous with the sky at the horizon: the sky clamps its height at 0 there, and
    ///   either look starts from that colour.
    /// </remarks>
    public static class Horizon
    {
        /// <summary>Half the map's side, metres (TerrainManager.RAW_RESOLUTION x RAW_CELL_SIZE / 2, verified 2026-10-02).</summary>
        public const double MapHalf = 8640.0;

        public const double EarthRadius = 6371000.0;

        /// <summary>The ground comes in through the haze over this much (a sine, ~0.3 deg) past the true horizon.</summary>
        public const double GroundEase = 0.005;

        public enum Look
        {
            /// <summary>A ground under the haze (UE's sky atmosphere's planet).</summary>
            Haze = 0,

            /// <summary>The sky carried on downward.</summary>
            Sky = 1,
        }

        /// <summary>The sine of the dip: how far below the level the true horizon lies seen from this height (m).</summary>
        public static double DipSin(double height)
        {
            double h = Math.Max(0.0, height);
            return Math.Sqrt(h * (h + 2.0 * EarthRadius)) / (h + EarthRadius);
        }

        /// <summary>
        /// How far along a ray (dirY its vertical component, below 0) the round ground is met, from
        /// this height above it; +infinity past the horizon. The stable root (no cancellation).
        /// </summary>
        public static double SphereDistance(double height, double dirY)
        {
            if (-dirY <= DipSin(height))
                return double.PositiveInfinity;

            double k = height + EarthRadius;
            double c = height * (height + 2.0 * EarthRadius);
            double disc = k * k * dirY * dirY - c;
            return c / (-k * dirY + Math.Sqrt(Math.Max(0.0, disc)));
        }

        /// <summary>How far past the map's edge a point lies (metres, negative inside).</summary>
        public static double Outside(double x, double z)
        {
            return Math.Max(Math.Abs(x), Math.Abs(z)) - MapHalf;
        }

        /// <summary>The map faded into the distance: 0 deeper inside than width, 1 from the edge out.</summary>
        public static double EdgeWeight(double outside, double width)
        {
            return SmoothStep(-Math.Max(1.0, width), 0.0, outside);
        }

        /// <summary>
        /// The softer horizon (the row "Horizon softness"; the author, 2026-12-20, with a Cities: Skylines 2 sea: "the
        /// horizon is like a linear gradient, can we try to make ours the same?"): the sea blended into the sky in a band
        /// under the line where the map ends, exp(-(a / width)^2) with a the angle under that line: all sky at the line and
        /// level there, so the eye finds no edge, half at 0.48 degree (1.6% of the picture's height at 30 degrees of view; the
        /// CS2 picture's sea is half the sky's at 3.5%), a tenth at 0.86 (2.8%: as far into the map as 0.1.5's 10% from 450 m up, less from higher).
        /// By the angle, not by the share of the way to the map's edge as until 0.1.5: that band was under 1% of the picture
        /// from high up (a line again) and over 15% from lower down at the same setting (the author, 2026-12-25: "higher
        /// values are causing the map edge to really diminish"). Never further in from the edge than <see cref="SoftReach"/>.
        /// Tangents: the ray's own, down / s, against the edge's, height / S, s / S the share of the way. Less of it near
        /// (<see cref="SoftNear"/>: a camera close to the edge, a player building there; the edge fade ends the map there); the
        /// last <see cref="SoftCut"/> taken off, so what is near is left to the bit.
        /// </summary>
        public const double SoftWidth = 0.01;

        /// <summary>
        /// Metres of the sea's surface in from the map's edge, along the ray, at which none of it is left, whatever the row (the author,
        /// 2026-12-25, from low over the water: "Horizon band softness is now affecting everything at this camera level": from 60 m up the
        /// angle alone took 5 to 9 km of sea, the bay in front of a city with it). From low the band is thinner for it, a few lines.
        /// </summary>
        public const double SoftReach = 3000.0;

        /// <summary>Metres: nearer than this the softness goes with the fourth power of the distance.</summary>
        public const double SoftNear = 3000.0;

        public const double SoftCut = 0.005;

        /// <summary>
        /// The line is the sea's end (the depth has the seabed), up to this share of the bed's way to the edge; from there it
        /// goes over to the bed's own, all sky at its edge, where what is drawn ends.
        /// </summary>
        public const double SoftBed = 0.85;

        /// <summary>
        /// Metres above the sea's level: all of the softness up to the first, none from the second (2026-12-20, the author on
        /// the first version, which took all that was far: "pretty cool on the horizon itself, but it's heavily affecting
        /// mountains and areas that are far", a fog the Natural look does not have). A beach goes over from one to the other.
        /// </summary>
        public const double SoftLow = 2.0;
        public const double SoftHigh = 15.0;

        /// <summary>
        /// How far a point is blended into the sky below the horizon, 0..1 (HorizonSoft.cginc does the same): the camera at
        /// (eyeX, eyeZ), height above the sea, the point (x, y, z) from it, metres.
        /// </summary>
        public static double SoftWeight(double eyeX, double eyeZ, double height, double x, double y, double z, double softness)
        {
            double roomX = Math.Max(1.0, MapHalf - (x >= 0.0 ? eyeX : -eyeX));
            double roomZ = Math.Max(1.0, MapHalf - (z >= 0.0 ? eyeZ : -eyeZ));
            double r = Math.Min(1.0, Math.Max(Math.Abs(x) / roomX, Math.Abs(z) / roomZ));
            double h = Math.Max(1.0, height);
            double land = SmoothStep(SoftLow, SoftHigh, h + y);
            double square = Math.Max(1.0, x * x + z * z);
            double down = Math.Max(0.0, -y);
            double surface = h / Math.Max(down, h);
            double bed = surface + (1.0 - surface) * SmoothStep(SoftBed, 1.0, r);
            double edge = r * bed * Math.Max(down, h);
            double under = Math.Max(0.0, down - edge) * Math.Sqrt(square) / (square + down * edge);
            double a = under / (SoftWidth * Math.Max(1e-3, softness));
            double reach = 1.0 - SmoothStep(0.0, SoftReach, Math.Sqrt(square) * Math.Max(0.0, 1.0 / Math.Max(1e-4, r) - bed));
            double away = Math.Min(1.0, (x * x + y * y + z * z) * surface * surface / (SoftNear * SoftNear));
            double w = Math.Max(0.0, Math.Min(1.0, (Math.Exp(-Math.Min(80.0, a * a)) * away * away * reach - SoftCut) / (1.0 - SoftCut)));
            return softness < 1e-6 ? 0.0 : w * (1.0 - land);
        }

        /// <summary>
        /// How much of Volumetric Weather's haze lies over the sky at and under the horizon, 0..1, seen from `under` metres below
        /// its clouds' base (its CloudRaymarchPass.cginc, the haze from below, for rays up to 2 degrees over the horizon;
        /// _HorizonHaze's x and y). It is laid on the empty sky alone: the sea blended into that sky without it ended on a line
        /// (the author, 2026-12-25: 211 / 224 / 246 over it, 191 / 221 / 255 under it). From the clouds' height up its haze
        /// starts past the map's edge, at nothing: none here.
        /// </summary>
        public static double CloudVeil(double strength, double deck, double under)
        {
            return Math.Max(0.0, Math.Min(1.0, strength * SmoothStep(0.0, 280.0, under) * (0.35 + 0.65 * deck)));
        }

        /// <summary>The cover up to which that haze stays dark on Natural's nights, and from where it is Volumetric Weather's own again.</summary>
        public const double DarkHazeTo = 0.40, HazeAsItIsFrom = 0.85;

        /// <summary>
        /// How much of its light Volumetric Weather's haze keeps on Natural's nights, 0..1 (1 = as it is). It is there from a cover
        /// of 20% up, in its clouds' light, moon and all: a grey band over Natural's near-black horizon under a nearly open sky
        /// (the author, 2026-12-28, at 15%). Dark, the far clouds still go into the air, but a night's. As it is: with the sun over
        /// <see cref="RealSky.AtmosphereFadeFrom"/> (day, sunset and twilight), under Cinematic's sky (<paramref name="skyStyle"/> 1),
        /// under a closed sky, and from the clouds' height up, where Volumetric Weather darkens it itself (<paramref name="under"/>:
        /// metres under their base).
        /// </summary>
        public static double NightHazeLeft(double cover, double sunDeg, double skyStyle, double under)
        {
            double night = 1.0 - SmoothStep(RealSky.AtmosphereNight, RealSky.AtmosphereFadeFrom, sunDeg);
            double natural = 1.0 - Math.Max(0.0, Math.Min(1.0, skyStyle));
            double open = 1.0 - SmoothStep(DarkHazeTo, HazeAsItIsFrom, cover);
            return 1.0 - night * natural * open * SmoothStep(0.0, 280.0, under);
        }

        /// <summary>
        /// The darkest night colours Natural holds the game's to (the author, 2026-12-29: their main city's night horizon on every
        /// map): the shader's _NightHorizonColor and _NightZenithColor (a theme's late night zenith x 0.01) there. The game's night
        /// sky is horizon x x (2 - x), x = zenith x 8 / max(y + 0.06, 0.06), then squared: with the game's own zenith
        /// (0.196 / 0.278 / 0.388) a blue band at and under the horizon, some 30 times as bright as with this one.
        /// </summary>
        public static readonly Rgb DarkNightHorizon = new Rgb(0.4, 0.4117647, 0.4392157);
        public static readonly Rgb DarkNightZenith = new Rgb(0.000235294122, 0.000470588244, 0.0007450981);

        /// <summary>The sun's height (degrees) from which those are eased in.</summary>
        public const double NightColourFrom = -6.0;

        /// <summary>
        /// One of the game's two night colours on Natural's nights: no channel over <paramref name="dark"/>'s (a darker theme keeps its
        /// own). All of it by <see cref="RealSky.AtmosphereFadeFrom"/>, where the real sky starts to give way to that glow (over it the
        /// glow is held off whole, so easing in from <see cref="NightColourFrom"/> shows nothing); eased in only from there down it let
        /// 0.0065 of the game's own theme's 0.076 through at -10.75 degrees. Not under Cinematic's sky (<paramref name="skyStyle"/> 1), whose night base is
        /// drawn in the glow's place.
        /// </summary>
        public static Rgb NightColour(Rgb own, Rgb dark, double sunDeg, double skyStyle)
        {
            double weight = (1.0 - SmoothStep(RealSky.AtmosphereFadeFrom, NightColourFrom, sunDeg)) * (1.0 - Math.Max(0.0, Math.Min(1.0, skyStyle)));
            if (!(weight > 0.0))
                return own;
            return Rgb.Lerp(own, new Rgb(Math.Min(own.R, dark.R), Math.Min(own.G, dark.G), Math.Min(own.B, dark.B)), weight);
        }

        public static double SmoothStep(double a, double b, double x)
        {
            double t = Math.Max(0.0, Math.Min(1.0, (x - a) / (b - a)));
            return t * t * (3.0 - 2.0 * t);
        }

        /// <summary>
        /// The sky under this cloud cover at this height (its sine): toward the CIE standard overcast
        /// sky (Moon &amp; Spencer 1942; CIE S 011 type 1), L = Lz (1 + 2 sin h) / 3 with Lz = 9/7 E/pi,
        /// a third as bright at the horizon as overhead. cloudLight: the clouds' colour (unit
        /// luminance) x the overcast sky's light on the level, E/pi.
        /// </summary>
        public static Rgb UnderCloud(Rgb c, double sinElevation, double cover, Rgb cloudLight)
        {
            Rgb overcast = cloudLight * (3.0 * (1.0 + 2.0 * Math.Max(0.0, Math.Min(1.0, sinElevation))) / 7.0);
            return Rgb.Lerp(c, overcast, Math.Max(0.0, Math.Min(1.0, cover)));
        }

        /// <summary>
        /// The real sky's light along a direction under the cloud: what the published cube holds
        /// (RealLight/SkyLightCube, <see cref="SkyLightCube"/>) -- shown: the sky as drawn along it
        /// (the model's own since 2026-11-14: no horizon look to take out of it any more).
        /// </summary>
        public static Rgb SkyLightAlong(double[] dir, Rgb shown, double cover, Rgb cloudLight)
        {
            return UnderCloud(shown, dir[1], cover, cloudLight);
        }

        /// <summary>
        /// The ground's light under the haze: a grey of this albedo lit by the sun on the level and the
        /// shade's light from above (linear, game units -- the light the scene is lit by).
        /// </summary>
        public static Rgb Ground(double albedo, Rgb sunLight, double sunDirY, Rgb upLight)
        {
            return (sunLight * Math.Max(0.0, sunDirY) + upLight) * Math.Max(0.0, albedo);
        }

        /// <summary>Everything the colour below the horizon needs for one frame.</summary>
        public sealed class Params
        {
            public Look Look = Look.Haze;

            /// <summary>The camera above the ground's level (the sea's), metres.</summary>
            public double Height = 700.0;

            /// <summary>The ground's light (<see cref="Ground"/>).</summary>
            public Rgb Ground;

            /// <summary>The haze's extinction at sea level, per metre (<see cref="Air.AerosolSigma"/>).</summary>
            public double AerosolSigma;

            /// <summary>How far in from the map's edge it fades into the distance, metres.</summary>
            public double EdgeFade = 1000.0;

            /// <summary>The softer horizon (<see cref="SoftWeight"/>): 1 its usual width, 0 none.</summary>
            public double Softness = 1.0;

            /// <summary>
            /// Sea level in world metres. The camera can move after Refresh sets <see cref="Height"/>.
            /// The shaders subtract this level from the rendering camera's y so a zoom cannot move
            /// the sea across the 2..15 m band that separates it from land.
            /// </summary>
            public double SeaLevel;
        }

        /// <summary>
        /// The colour along a unit direction past the map -- the shader's, in double precision. skyAt
        /// gives the real sky's colour as drawn along a direction at a height (RealSky.ColourAt: the
        /// uniforms' brightness and look included). Above the horizon: the sky.
        /// </summary>
        public static Rgb Colour(Params p, double[] dir, Func<double[], double, Rgb> skyAt)
        {
            if (dir[1] >= 0.0)
                return skyAt(dir, dir[1]);

            if (p.Look == Look.Sky)
                return skyAt(dir, -dir[1]);

            // The horizon's colour in this azimuth (the sky's height clamped at 0): the haze's.
            Rgb air = skyAt(dir, 0.0);
            double transmittance = GroundTransmittance(p, dir[1]);
            return p.Ground * transmittance + air * (1.0 - transmittance);
        }

        /// <summary>What reaches the camera of the ground's light along a ray (dirY below 0): 0 past the true horizon.</summary>
        public static double GroundTransmittance(Params p, double dirY)
        {
            double h = Math.Max(1.0, p.Height);
            double t = SphereDistance(h, dirY);
            if (double.IsInfinity(t))
                return 0.0;

            double tau = p.AerosolSigma * Air.OpticalDepth(h, 0.0, t, Air.AerosolHeight) +
                         Air.RayleighSigma * Air.OpticalDepth(h, 0.0, t, Air.RayleighHeight);

            // Eased in past the true horizon: the straight ray's haze leaves ~2% of the ground there,
            // which would draw a line.
            return Math.Exp(-tau) * Math.Min(1.0, (-dirY - DipSin(h)) / GroundEase);
        }
    }
}
