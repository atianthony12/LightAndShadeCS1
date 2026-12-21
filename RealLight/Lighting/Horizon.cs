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
        /// The softer horizon (the row "Horizon softness", 2026-12-20, the author with a Cities: Skylines 2 sea: "the
        /// horizon is like a linear gradient, can we try to make ours the same?"). Measured in that picture, in linear
        /// light, the sky's share of the sea goes as 1 - exp(-k / a), a the angle under the horizon line, k 2.4% of
        /// the picture's height (within 10% from 0.5% to 14% under it): Koschmieder's law for a level sea, whose
        /// distance goes as 1 / a. Ours stands from the line the map's edge makes, not the true horizon's: with r the
        /// share of the way to the edge, r / (1 - r) is that 1 / a, all of the sky at the edge whatever the view. By r^4 /
        /// (1 - r), so the city keeps its colours (the author's haze is 0%): the tonemapper lifts a little of the sky's light far
        /// over a dark wall (r^3 x 2.5, as first built, took one 3 km away from code 40 to 89; this to 42, from 300 m up, the
        /// edge 10 km away). As shown, the sea is half the sky's at 3.5% of the picture's height under the line from 600 m
        /// up, as in that picture, and at 2% from 300 m. Less of it near (<see cref="SoftNear"/>: a camera close to the edge, a player building there)
        /// and looking down (<see cref="SoftSteep"/>: the line is far above); the last <see cref="SoftCut"/> taken
        /// off, so what is near is left to the bit.
        /// </summary>
        public const double SoftStrength = 1.0;

        /// <summary>Metres: nearer than this the softness goes with the fourth power of the distance.</summary>
        public const double SoftNear = 3000.0;

        /// <summary>The sine looked down at which the softness is halved (5.7 degrees).</summary>
        public const double SoftSteep = 0.1;

        public const double SoftCut = 0.005;

        /// <summary>
        /// Under the sea's level the point is taken on that level (the depth has the seabed), up to this share of the bed's way
        /// to the edge; from there it goes over to the bed itself, all sky at its edge, where what is drawn ends.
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
        /// How far a point is hazed into the sky below the horizon, 0..1 (HorizonSoft.cginc does the same): the camera at
        /// (eyeX, eyeZ), height above the sea, the point (x, y, z) from it, metres.
        /// </summary>
        public static double SoftWeight(double eyeX, double eyeZ, double height, double x, double y, double z, double softness)
        {
            double roomX = Math.Max(1.0, MapHalf - (x >= 0.0 ? eyeX : -eyeX));
            double roomZ = Math.Max(1.0, MapHalf - (z >= 0.0 ? eyeZ : -eyeZ));
            double r = Math.Min(1.0, Math.Max(Math.Abs(x) / roomX, Math.Abs(z) / roomZ));
            double h = Math.Max(1.0, height);
            double land = SmoothStep(SoftLow, SoftHigh, h + y);
            double surface = h / Math.Max(-y, h);
            r *= surface + (1.0 - surface) * SmoothStep(SoftBed, 1.0, r);
            x *= surface;
            y *= surface;
            z *= surface;
            double square = Math.Max(1.0, x * x + y * y + z * z);
            double away = Math.Min(1.0, square / (SoftNear * SoftNear));
            away *= away;
            double down = Math.Max(0.0, -y);
            double level = 1.0 / (1.0 + down * down / (square * SoftSteep * SoftSteep));
            double tau = SoftStrength * Math.Max(0.0, softness) * r * r * r * r / Math.Max(1e-5, 1.0 - r) * away * level;
            return Math.Max(0.0, Math.Min(1.0, (1.0 - Math.Exp(-tau) - SoftCut) / (1.0 - SoftCut))) * (1.0 - land);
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

            /// <summary>The softer horizon (<see cref="SoftWeight"/>): 1 as measured, 0 none.</summary>
            public double Softness = 0.1;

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
